using System.Diagnostics;
using System.Runtime.InteropServices;

#pragma warning disable CA1508 // The analyzer cannot see values written through pointers by native calls

namespace SixPence;

// Use native COM vtables so GetBuffer / ReleaseBuffer do not involve RCWs or marshalled arrays.
sealed unsafe class Wasapi : IDisposable
{
    [DllImport("ole32")] static extern int CoInitializeEx(nint reserved, uint flags);
    [DllImport("ole32")] static extern void CoUninitialize();
    [DllImport("ole32")] static extern int CoCreateInstance(in Guid cls, nint outer, uint context, in Guid iid, out nint value);
    [DllImport("avrt", CharSet = CharSet.Unicode)] static extern nint AvSetMmThreadCharacteristicsW(string task, ref uint index);
    [DllImport("avrt")] static extern bool AvRevertMmThreadCharacteristics(nint handle);
    static nint Method(nint obj, int slot) => (*(nint**)obj)[slot];
    static void Check(int hr)
    {
        if (hr < 0)
        {
            Marshal.ThrowExceptionForHR(hr);
        }
    }
    readonly AutoResetEvent pulse = new(false);
    readonly ManualResetEventSlim ready = new(false);
    readonly Thread worker;
    volatile bool quitting;
    public Performance Live { get; private set; } = null!;
    public long Frames, Bytes;
    public double Seconds;
    public float Peak;
    public bool Failed;

    public Wasapi()
    {
        worker = new Thread(Run) { IsBackground = true, Name = "Sixpence WASAPI", Priority = ThreadPriority.Highest };
        worker.Start();
        ready.Wait();
    }

    void Run()
    {
        nint enumerator = 0, device = 0, client = 0, render = 0, format = 0, mm = 0;
        int com = CoInitializeEx(0, 0);
        try
        {
            Check(com);
            Check(CoCreateInstance(new("bcde0395-e52f-467c-8e3d-c4579291692e"), 0, 23,
                new("a95664d2-9614-4f35-a746-de8db63617e6"), out enumerator));
            Check(((delegate* unmanaged[Stdcall]<nint, int, int, nint*, int>)Method(enumerator, 4))(enumerator, 0, 0, &device));
            Guid client3 = new("7ed4ee07-8e67-4cd4-8c1a-2b7a5987ad42");
            var activate = (delegate* unmanaged[Stdcall]<nint, Guid*, uint, nint, nint*, int>)Method(device, 3);
            Check(activate(device, &client3, 23, 0, &client));
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Method(client, 8))(client, &format));
            int rate = *(int*)(format + 4), channels = *(ushort*)(format + 2);
            int tag = *(ushort*)format;
            if (tag == 65534)
            {
                tag = *(ushort*)(format + 24);
            }

            if (tag != 3 || *(ushort*)(format + 14) != 32 || rate < 32000 || channels < 1)
            {
                throw new NotSupportedException("Need a float WASAPI mix format at 32 kHz or higher.");
            }

            const int events = 0x40000;
            uint period = 0, unit = 0, min = 0, max = 0, normal = 0;
            int hr = ((delegate* unmanaged[Stdcall]<nint, nint, uint*, uint*, uint*, uint*, int>)Method(client, 18))
                (client, format, &normal, &unit, &min, &max);
            if (hr >= 0 && unit > 0)
            {
                period = Math.Clamp((uint)Math.Ceiling(rate * .004 / unit) * unit, min, max);
                hr = ((delegate* unmanaged[Stdcall]<nint, int, uint, nint, nint, int>)Method(client, 20))
                    (client, events, period, format, 0);
            }
            Console.WriteLine($"IAudioClient3 range {min}..{max} step {unit}, default {normal}, requested {period}, HRESULT {hr:X8}");
            if (hr < 0 || period == 0)
            {
                Marshal.Release(client);
                client = 0;
                Check(activate(device, &client3, 23, 0, &client));
                long normalDuration = 0;
                Check(((delegate* unmanaged[Stdcall]<nint, long*, nint, int>)Method(client, 9))(client, &normalDuration, 0));
                period = (uint)Math.Round(normalDuration * rate / 1e7);
                Check(((delegate* unmanaged[Stdcall]<nint, int, int, long, long, nint, nint, int>)Method(client, 3))
                    (client, 0, events, 0, 0, format, 0));
            }
            uint capacity = 0;
            long latency = 0;
            Check(((delegate* unmanaged[Stdcall]<nint, uint*, int>)Method(client, 4))(client, &capacity));
            Check(((delegate* unmanaged[Stdcall]<nint, long*, int>)Method(client, 5))(client, &latency));
            Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Method(client, 13))(client, pulse.SafeWaitHandle.DangerousGetHandle()));
            Guid service = new("f294acfc-3146-4483-a7bf-addca7c260e2");
            Check(((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Method(client, 14))(client, &service, &render));
            // Keep one period plus a little scheduling margin queued, not the entire endpoint buffer.
            uint target = Math.Min(capacity, period + (uint)(rate * .0035));
            Live = new(new Rig(rate)) { Audio = $"{rate} HZ  {period}F PERIOD  {capacity}F BUF  {target * 1000.0 / rate:F1} MS QUEUE" };
            Console.WriteLine($"WASAPI {Live.Audio}, {channels} ch, {period * 1000.0 / rate:F2} ms period / {capacity * 1000.0 / rate:F2} ms buffer, stream latency API {latency / 10000d:F2} ms");
            uint task = 0;
            mm = AvSetMmThreadCharacteristicsW("Pro Audio", ref task);
            Pump(client, render, rate, channels, target, period);
        }
        catch (Exception e)
        {
            Failed = true;
            Live ??= new(new Rig(48000));
            Live.Audio = $"AUDIO OFFLINE  {e.HResult:X8}";
            Console.Error.WriteLine(e);
        }
        finally
        {
            ready.Set();
            if (mm != 0)
            {
                AvRevertMmThreadCharacteristics(mm);
            }

            if (format != 0)
            {
                Marshal.FreeCoTaskMem(format);
            }

            if (render != 0)
            {
                Marshal.Release(render);
            }

            if (client != 0)
            {
                Marshal.Release(client);
            }

            if (device != 0)
            {
                Marshal.Release(device);
            }

            if (enumerator != 0)
            {
                Marshal.Release(enumerator);
            }

            if (com >= 0)
            {
                CoUninitialize();
            }
        }
    }

    void Pump(nint client, nint render, int rate, int channels, uint target, uint period)
    {
        var acquire = (delegate* unmanaged[Stdcall]<nint, uint, float**, int>)Method(render, 3);
        var submit = (delegate* unmanaged[Stdcall]<nint, uint, uint, int>)Method(render, 4);
        var padding = (delegate* unmanaged[Stdcall]<nint, uint*, int>)Method(client, 6);
        float* samples;
        var rig = Live.Rig;
        for (int i = 0; i < rate / 3; i++)
        {
            rig.Sample(out _);
        }

        Check(acquire(render, target, &samples));
        Check(submit(render, target, 2));
        Check(((delegate* unmanaged[Stdcall]<nint, int>)Method(client, 10))(client));
        ready.Set();
        long previous = Stopwatch.GetTimestamp();
        long startBytes = GC.GetAllocatedBytesForCurrentThread();
        long calls = 0, totalPending = 0;
        while (!quitting)
        {
            if (!pulse.WaitOne(1000))
            {
                throw new TimeoutException("WASAPI event stalled");
            }

            if (quitting)
            {
                break;
            }

            long start = Stopwatch.GetTimestamp();
            uint pending = 0;
            Check(padding(client, &pending));
            if (pending >= target)
            {
                continue;
            }

            uint n = target - pending;
            calls++;
            totalPending += pending;
            if (pending == 0 && Frames > 0 && (target > period || (start - previous) * rate > 1.7 * period * Stopwatch.Frequency))
            {
                Live.Underruns++;
            }

            previous = start;
            Check(acquire(render, n, &samples));
            Live.Drain((int)n);
            float peak = 0;
            for (int i = 0; i < n; i++)
            {
                float l = rig.Sample(out float r);
                peak = Math.Max(peak, Math.Max(Math.Abs(l), Math.Abs(r)));
                *samples++ = channels == 1 ? (l + r) * .5f : l;
                if (channels > 1)
                {
                    *samples++ = r;
                }

                for (int c = 2; c < channels; c++)
                {
                    *samples++ = 0;
                }
            }
            Check(submit(render, n, 0));
            if (Frames < rate && Frames + n >= rate)
            {
                startBytes = GC.GetAllocatedBytesForCurrentThread();
            }

            Frames += n;
            Peak = Math.Max(peak, Peak);
            Live.Peak = Math.Max(peak, Live.Peak * .97f);
            var seconds = (Stopwatch.GetTimestamp() - start) / (double)Stopwatch.Frequency;
            Seconds += seconds;
            Live.Cpu += .035f * ((float)(seconds * rate / n) - Live.Cpu);
        }
        Bytes = GC.GetAllocatedBytesForCurrentThread() - startBytes;
        Check(((delegate* unmanaged[Stdcall]<nint, int>)Method(client, 11))(client));
        Console.WriteLine($"Queue: {totalPending / (double)Math.Max(calls, 1):F1} frames mean before refill, {target} after");
    }

    public void Dispose()
    {
        quitting = true;
        pulse.Set();
        worker.Join();
        ready.Dispose();
        pulse.Dispose();
        Console.WriteLine($"Audio: {Frames} frames, {Seconds * Live.Rig.Rate / Math.Max(Frames, 1):P2} render load, {Live.Underruns} suspected underruns, {Bytes} managed bytes after 1s, {Peak:F4} peak");
    }
}
