using System;
using System.Diagnostics;
using System.Globalization;
using MusicalChairs;

internal static class CsharpcEntryPoint
{
    private const int Count = 100000;
    private const int Warmup = 20;
    private const int Measured = 120;
    private const int Replay = 12;
    private const ulong Seed = 0x484D494D43483101UL;

    private static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (args.Length != 0 && args[0] == "--startup-probe")
        {
            Console.WriteLine("STARTUP_OK");
            return 0;
        }
        for (int version = 1; version <= 8; version++)
        {
            RunVersion(version);
        }
        return 0;
    }

    private static void RunVersion(int version)
    {
        Simulation simulation = new Simulation(Count, version, Seed);
        for (int i = 0; i < Warmup; i++)
        {
            simulation.Tick();
        }

        double[] samples = new double[Measured];
        long allocated = 0;
        ulong checksum = 0;
        for (int i = 0; i < Measured; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            long started = Stopwatch.GetTimestamp();
            simulation.Tick();
            checksum = simulation.Digest();
            long elapsed = Stopwatch.GetTimestamp() - started;
            allocated += GC.GetAllocatedBytesForCurrentThread() - before;
            samples[i] = elapsed * 1000.0 / Stopwatch.Frequency;
        }

        ulong replayChecksum = 0;
        if (version == 8)
        {
            Simulation.Snapshot snapshot = simulation.Capture();
            for (int i = 0; i < Replay; i++)
            {
                simulation.Tick();
                replayChecksum = simulation.Digest();
            }
            ulong forwardDigest = replayChecksum;
            simulation.Restore(snapshot);
            for (int i = 0; i < Replay; i++)
            {
                simulation.Tick();
                replayChecksum = simulation.Digest();
            }
            if (forwardDigest != replayChecksum)
            {
                throw new InvalidOperationException("V8 rollback replay produced a different digest.");
            }
        }

        Array.Sort(samples);
        double totalMs = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            totalMs += samples[i];
        }
        Console.WriteLine(
            "RESULT|{0}|{1:F6}|{2:F6}|{3:F2}|{4:F2}|{5}|{6}|{7:F2}",
            version, samples[Measured / 2], samples[(int)Math.Ceiling(Measured * 0.99) - 1],
            Measured * 1000.0 / totalMs, (double)allocated / Measured,
            checksum.ToString("X16", CultureInfo.InvariantCulture),
            replayChecksum.ToString("X16", CultureInfo.InvariantCulture),
            Process.GetCurrentProcess().PeakWorkingSet64 / (1024.0 * 1024.0));
    }
}
