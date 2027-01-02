using System.Runtime.InteropServices;

namespace SixPence;

sealed class MidiInput : IDisposable
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Caps
    {
        public ushort Manufacturer, Product;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        public uint Support;
    }
    delegate void Callback(nint handle, uint message, nint instance, nuint data, nuint time);
    [DllImport("winmm")] static extern uint midiInGetNumDevs();
    [DllImport("winmm")] static extern uint midiInGetDevCapsW(nuint id, out Caps caps, uint size);
    [DllImport("winmm")] static extern uint midiInOpen(out nint handle, uint id, Callback callback, nint instance, uint flags);
    [DllImport("winmm")] static extern uint midiInStart(nint handle);
    [DllImport("winmm")] static extern uint midiInStop(nint handle);
    [DllImport("winmm")] static extern uint midiInClose(nint handle);
    readonly Callback receive;
    readonly Performance live;
    readonly string filter;
    nint handle;
    long next;
    uint device;

    public MidiInput(Performance performance, string match)
    {
        live = performance;
        filter = match;
        receive = Receive;
    }

    void Receive(nint _, uint msg, nint instance, nuint data, nuint time)
    {
        if (msg is 0x3c3 or 0x3cc)
        {
            live.Midi.Send((int)data);
        }
    }

    public void Refresh()
    {
        if (Environment.TickCount64 < next)
        {
            return;
        }

        next = Environment.TickCount64 + 1200;
        uint total = midiInGetNumDevs(), chosen = total;
        string name = "";
        for (uint i = 0; i < total; i++)
        {
            if (midiInGetDevCapsW(i, out Caps c, (uint)Marshal.SizeOf<Caps>()) != 0 ||
                !c.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            bool preferred = c.Name.Contains("M-VAVE", StringComparison.OrdinalIgnoreCase) ||
                c.Name.Replace("-", "").Contains("FM1", StringComparison.OrdinalIgnoreCase);
            if (chosen == total || preferred)
            { chosen = i; name = c.Name; }
            if (preferred)
            {
                break;
            }
        }
        if (handle != 0 && chosen != total && device == chosen && name == live.Device)
        {
            return;
        }

        Dispose();
        live.Device = "NO MIDI";
        if (chosen == total)
        {
            return;
        }

        if (midiInOpen(out var h, chosen, receive, 0, 0x30000) == 0)
        {
            handle = h;
            if (midiInStart(h) == 0)
            { live.Device = name; device = chosen; return; }
            Dispose();
        }
        live.Device = "MIDI BUSY";
    }

    public void Dispose()
    {
        if (handle == 0)
        {
            return;
        }

        _ = midiInStop(handle);
        _ = midiInClose(handle);
        handle = 0;
        live.Keys.Send(0);
        GC.KeepAlive(receive);
    }
}
