using System.Diagnostics;
using System.Globalization;
using Aibou.Core.Jobs;
using Aibou.Core.Time;
using Aibou.World;

namespace MusicalChairs;

internal static class Program
{
    private const int ParticipantCount = 100_000;
    private const int WarmupTicks = 20;
    private const int MeasuredTicks = 120;
    private const int ReplayTicks = 12;
    private const ulong Seed = 0x484D494D43483101UL;

    private static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (Array.IndexOf(args, "--startup-probe") >= 0)
        {
            Console.WriteLine("STARTUP_OK");
            return 0;
        }

        try
        {
            int threads = ReadThreads(args);
            for (int version = 1; version <= 8; version++)
            {
                RunVersion(version, threads);
            }
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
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

    private static ParallelRange CreateParallelRange(JobScheduler scheduler, int threads)
    {
        var runner = new JobSchedulerRangeRunner(scheduler, threads);
        return runner.Run;
    }

    private sealed class JobSchedulerRangeRunner
    {
        private readonly JobScheduler _scheduler;
        private readonly int _threads;
        private readonly JobRangeDelegate _dispatchBody;
        private Action<int, int>? _currentBody;

        public JobSchedulerRangeRunner(JobScheduler scheduler, int threads)
        {
            _scheduler = scheduler;
            _threads = threads;
            _dispatchBody = InvokeCurrent;
        }

        public void Run(int count, Action<int, int> body)
        {
            _currentBody = body;
            _scheduler.Complete(_scheduler.DispatchParallelFor(
                count, Math.Max(1, count / (_threads * 4)),
                _dispatchBody, adaptiveInlineThreshold: 1));
            _currentBody = null;
        }

        private void InvokeCurrent(int start, int end, int workerIndex) => _currentBody!(start, end);
    }

    private static void RunVersion(int version, int threads)
    {
        using var scheduler = new JobScheduler(threads - 1);
        ParallelRange parallelRange = CreateParallelRange(scheduler, threads);
        var simulation = new Simulation(ParticipantCount, version, Seed, parallelRange);
        using var world = new EntityWorld(ParticipantCount + 1);
        for (int i = 0; i < ParticipantCount; i++)
        {
            EntityLifetime lifetime = world.Registry.GetLifetime(world.Registry.Allocate());
            simulation.EntitySerials[i] = lifetime.Serial;
        }

        using var frames = new FrameScheduler();
        var graphBuilder = new JobGraphBuilder();
        graphBuilder.Add(simulation.PrepareTick);
        JobGraph graph = graphBuilder.Compile();

        for (int i = 0; i < WarmupTicks; i++)
        {
            frames.StepFixed();
            scheduler.Complete(scheduler.Execute(graph));
            simulation.ProcessTick();
        }

        double[] samples = new double[MeasuredTicks];
        long allocationBytes = 0;
        ulong checksum = 0;
        for (int i = 0; i < MeasuredTicks; i++)
        {
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            long started = Stopwatch.GetTimestamp();
            frames.StepFixed();
            scheduler.Complete(scheduler.Execute(graph));
            simulation.ProcessTick();
            checksum = simulation.Digest();
            long elapsed = Stopwatch.GetTimestamp() - started;
            allocationBytes += GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            samples[i] = elapsed * 1000.0 / Stopwatch.Frequency;
        }

        ulong replayChecksum = 0;
        if (version == 8)
        {
            Simulation.Snapshot snapshot = simulation.Capture();
            for (int i = 0; i < ReplayTicks; i++)
            {
                simulation.Tick();
                replayChecksum = simulation.Digest();
            }
            ulong forwardDigest = replayChecksum;
            simulation.Restore(snapshot);
            for (int i = 0; i < ReplayTicks; i++)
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
        double p50 = samples[MeasuredTicks / 2];
        double p99 = samples[(int)Math.Ceiling(MeasuredTicks * 0.99) - 1];
        double totalMs = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            totalMs += samples[i];
        }
        double ticksPerSecond = MeasuredTicks * 1000.0 / totalMs;
        double allocationsPerTick = (double)allocationBytes / MeasuredTicks;
        double rssMb = Process.GetCurrentProcess().PeakWorkingSet64 / (1024.0 * 1024.0);

        Console.WriteLine(
            "RESULT|{0}|{1:F6}|{2:F6}|{3:F2}|{4:F2}|{5}|{6}|{7:F2}",
            version, p50, p99, ticksPerSecond, allocationsPerTick,
            checksum.ToString("X16", CultureInfo.InvariantCulture),
            replayChecksum.ToString("X16", CultureInfo.InvariantCulture), rssMb);
    }
}
