using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Aibou.Benchmarks.GameplayGc;

internal interface IGameplayFrameHost : IDisposable
{
    void Frame(RaidSimulation raid, int tick);
}

internal sealed record GameplayResult(
    GameplayOptions Options, string Mode, string Runtime, string Rid, string OS, bool DynamicCode,
    int Processors, bool ServerGC, string Latency, long StopwatchHz, string StateHash, string TickDigest,
    long ProcessAllocatedBytes, int Gen0, int Gen1, int Gen2, double PauseMs, double CpuSeconds,
    long StartRssBytes, long EndRssBytes, long ProcessPeakRssBytes, GameplayMetrics Metrics);

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(GameplayResult))]
internal sealed partial class GameplayJson : JsonSerializerContext;

internal static class GameplayRunner
{
    private static int Main(string[] args) => Run(args, null);

    internal static int Run(string[] args, Func<GameplayOptions, IGameplayFrameHost>? createHost)
    {
        if (args is ["--help"])
        {
            Console.WriteLine(GameplayOptions.Usage);
            return 0;
        }

        GameplayOptions options;
        try
        {
            options = GameplayOptions.Parse(args);
            if (options.Render && createHost is null)
            {
                throw new ArgumentException("Use Aibou.Benchmarks --gameplay-gc for --render.");
            }
        }
        catch (ArgumentException error)
        {
            Console.Error.WriteLine(error.Message);
            Console.Error.WriteLine(GameplayOptions.Usage);
            return 2;
        }

        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (options.Latency != "default")
        {
            var requested = options.Latency == "interactive" ? GCLatencyMode.Interactive : GCLatencyMode.LowLatency;
            GCSettings.LatencyMode = requested;
            if (GCSettings.LatencyMode != requested)
            {
                throw new InvalidOperationException($"Runtime did not accept {requested}.");
            }
        }

        using var host = options.Render ? createHost!(options) : null;
        var samples = new TickSample[options.Frames];
        var result = Measure(options, host, samples);
        string json = JsonSerializer.Serialize(result, GameplayJson.Default.GameplayResult);
        if (options.Output is { } output)
        {
            string path = Path.GetFullPath(output);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var raw = new StreamWriter(path + ".ticks.csv"))
            {
                raw.WriteLine("tick,startTimestamp,endTimestamp,raidBytes,scriptBytes,pressureBytes,hostBytes,pauseDelta100ns,digest");
                for (int i = 0; i < samples.Length; i++)
                {
                    ref readonly var s = ref samples[i];
                    raw.WriteLine($"{i},{s.Start},{s.End},{s.RaidBytes},{s.ScriptBytes},{s.PressureBytes},{s.HostBytes},{s.PauseTicks},{s.Digest:x16}");
                }
            }

            File.WriteAllText(path, json);
        }

        Console.WriteLine(json);
        return 0;
    }

    private static GameplayResult Measure(GameplayOptions o, IGameplayFrameHost? host, TickSample[] samples)
    {
        using var process = Process.GetCurrentProcess();
        var pressure = new GameplayPressure(o.HeapMiB, o.ChurnKiB);
        var raid = new RaidSimulation(o.Mode, o.Seed, o.Actors, o.Entities, o.Hz, o.Scripts);
        for (int i = 0; i < o.Warmup; i++)
        {
            raid.Step(i);
            pressure.Step(i);
            host?.Frame(raid, i);
        }

        long rss = process.WorkingSet64;
        var cpu = process.TotalProcessorTime;
        int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
        long allocated = GC.GetTotalAllocatedBytes(precise: true);
        long pause = GC.GetTotalPauseDuration().Ticks;
        long previousPause = pause;
        long origin = Stopwatch.GetTimestamp();
        for (int i = 0; i < samples.Length; i++)
        {
            if (o.Paced)
            {
                WaitUntil(origin + GameplayMetrics.Offset(i, o.Hz));
            }

            int tick = o.Warmup + i;
            long start = Stopwatch.GetTimestamp();
            long before = GC.GetAllocatedBytesForCurrentThread();
            ulong digest = raid.Step(tick);
            long afterRaid = GC.GetAllocatedBytesForCurrentThread();
            pressure.Step(tick);
            long afterPressure = GC.GetAllocatedBytesForCurrentThread();
            host?.Frame(raid, tick);
            long afterHost = GC.GetAllocatedBytesForCurrentThread();
            long end = Stopwatch.GetTimestamp();
            long currentPause = GC.GetTotalPauseDuration().Ticks;
            samples[i] = new(start - origin, end - origin, afterRaid - before - raid.ScriptBytes, afterPressure - afterRaid,
                afterHost - afterPressure, currentPause - previousPause, digest, raid.ScriptBytes);
            previousPause = currentPause;
        }

        allocated = GC.GetTotalAllocatedBytes(precise: true) - allocated;
        gen0 = GC.CollectionCount(0) - gen0;
        gen1 = GC.CollectionCount(1) - gen1;
        gen2 = GC.CollectionCount(2) - gen2;
        process.Refresh();
        cpu = process.TotalProcessorTime - cpu;
        long endRss = process.WorkingSet64, peak = process.PeakWorkingSet64;
        GC.KeepAlive(pressure);

        ulong hash = raid.StateHash();
        var reference = new RaidSimulation(RaidMode.Loop, o.Seed, o.Actors, o.Entities, o.Hz, o.Scripts);
        for (int tick = 0; tick < o.Warmup + o.Frames; tick++)
        {
            ulong digest = reference.Step(tick);
            if (tick >= o.Warmup && samples[tick - o.Warmup].Digest != digest)
            {
                throw new InvalidOperationException($"Raid replay diverged at tick {tick}.");
            }
        }

        if (hash != reference.StateHash())
        {
            throw new InvalidOperationException("Raid final state differs from the loop reference.");
        }

        return new(o, o.Mode.ToString(), RuntimeInformation.FrameworkDescription, RuntimeInformation.RuntimeIdentifier,
            RuntimeInformation.OSDescription, RuntimeFeature.IsDynamicCodeSupported, Environment.ProcessorCount,
            GCSettings.IsServerGC, GCSettings.LatencyMode.ToString(), Stopwatch.Frequency, hash.ToString("x16"),
            samples[^1].Digest.ToString("x16"), allocated, gen0, gen1, gen2,
            TimeSpan.FromTicks(previousPause - pause).TotalMilliseconds, cpu.TotalSeconds, rss, endRss, peak,
            GameplayMetrics.Calculate(samples, o.Hz, o.Paced));
    }

    private static void WaitUntil(long deadline)
    {
        long remaining;
        while ((remaining = deadline - Stopwatch.GetTimestamp()) > 0)
        {
            if (remaining > Stopwatch.Frequency / 500)
            {
                Thread.Sleep(1);
            }
            else
            {
                Thread.SpinWait(32);
            }
        }
    }
}
