using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
using MusicalChairs;

internal static class CsharpcEntryPoint
{
    private const int Count = 100000;
    private const int Warmup = 20;
    private const int Measured = 120;
    private const int Replay = 12;
    private const ulong Seed = 0x484D494D43483101UL;
    private static int _threads = 1;
    private static ParallelOptions _parallelOptions = new();

    private static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (Array.IndexOf(args, "--startup-probe") >= 0)
        {
            Console.WriteLine("STARTUP_OK");
            return 0;
        }
        _threads = ReadThreads(args);
        _parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = _threads };
        for (int version = 1; version <= 8; version++)
        {
            RunVersion(version);
        }
        return 0;
    }

    private static void RunVersion(int version)
    {
        ParallelRange? parallelRange = _threads == 1 ? null : RunParallel;
        Simulation simulation = new Simulation(Count, version, Seed, parallelRange);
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

    private static int ReadThreads(string[] args)
    {
        int index = Array.IndexOf(args, "--threads");
        if (index < 0)
        {
            return 1;
        }
        if (index + 1 >= args.Length ||
            !int.TryParse(args[index + 1], NumberStyles.None, CultureInfo.InvariantCulture, out int threads) ||
            threads < 1)
        {
            throw new ArgumentException("--threads must be a positive integer.");
        }
        return threads;
    }

    private static void RunParallel(int count, Action<int, int> body)
    {
        int batchSize = Math.Max(1, count / (_threads * 4));
        int batchCount = (count + batchSize - 1) / batchSize;
        Parallel.For(0, batchCount, _parallelOptions, batch =>
        {
            int start = batch * batchSize;
            body(start, Math.Min(start + batchSize, count));
        });
    }
}
