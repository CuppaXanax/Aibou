using System.Diagnostics;
using Aibou.Core.Time;
using Aibou.World;

namespace Aibou.Benchmarks.Core;

/// <summary>Runs paced and unpaced arena sweeps, with a matched fixed-step timer microbenchmark.</summary>
public static class AegisArenaBenchmark
{
    public static void Run(bool quick, TextWriter output)
    {
        int count = quick ? 12 : 240;
        ulong[] reference = new ulong[16 + count * 2];
        output.WriteLine("Aegis Arena | movers 100000 shots 20000 bots 100 bodies 2000 nav 500 particles 50000 scripts 600");
        output.WriteLine("workers bg | 60Hz CPU p50/p95/p99/max (ms) | unpaced ticks/s | wait B/frame | start B | pump nodes | digest");
        foreach (bool background in new[] { false, true })
        {
            foreach (int workers in new[] { 0, 1, 2, 4, 8 })
            {
                using var arena = new AegisArenaSimulation(workers, background);
                int tick = 0;
                void Step()
                {
                    ulong digest = arena.Step();
                    if (workers == 0 && !background)
                    {
                        reference[tick] = digest;
                    }
                    else if (digest != reference[tick])
                    {
                        throw new InvalidOperationException($"Determinism failure: tick {tick}, workers {workers}, background {background}.");
                    }
                    tick++;
                }
                for (int i = 0; i < 16; i++)
                {
                    Step();
                }
                var latencies = new double[count];
                long begin = Stopwatch.GetTimestamp();
                for (int i = 0; i < count; i++)
                {
                    long start = Stopwatch.GetTimestamp();
                    Step();
                    latencies[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    var next = TimeSpan.FromSeconds((i + 1) / 60d);
                    var slack = next - Stopwatch.GetElapsedTime(begin);
                    if (slack.TotalMilliseconds > 2)
                    {
                        Thread.Sleep(slack - TimeSpan.FromMilliseconds(1));
                    }
                    while (Stopwatch.GetElapsedTime(begin) < next)
                    {
                        Thread.SpinWait(32);
                    }
                }
                begin = Stopwatch.GetTimestamp();
                for (int i = 0; i < count; i++)
                {
                    Step();
                }
                double rate = count / Stopwatch.GetElapsedTime(begin).TotalSeconds;
                Array.Sort(latencies);
                double P(double fraction) => latencies[(int)Math.Ceiling(fraction * count) - 1];
                output.WriteLine($"{workers,3} {(background ? "on" : "off"),3} | {P(.5):F3}/{P(.95):F3}/{P(.99):F3}/{P(1):F3} | {rate:F1} | " +
                    $"{(double)arena.ResumeBytes / arena.MeasuredFrames:F2} | {arena.StartupBytes} | {arena.Pumped} | {reference[^1]:X16}");
            }
        }
        output.WriteLine($"Exact digest parity: {reference.Length} ticks across all configurations. Cooperative pump budget 1 ms.");
        CompareTimers(quick ? 100 : 1000, output);
    }

    private struct Timer
    {
        public int Remaining;
        public int Events;
    }

    private static void CompareTimers(int steps, TextWriter output)
    {
        int? crossover = null;
        foreach (int size in new[] { 1, 16, 100, 600, 2000 })
        {
            using var frames = new FrameScheduler();
            var timers = new ComponentTable<Timer>(size);
            var operations = new Task[size];
            int resumes = 0;
            async Task Run()
            {
                for (int j = 0; j < (steps + 22) / 2; j++)
                {
                    await frames.DelayGameAsync(TimeSpan.FromMilliseconds(25));
                    resumes++;
                }
            }
            for (int i = 0; i < size; i++)
            {
                timers.Set(new EntityId(i, 1), new Timer { Remaining = 2 });
                operations[i] = Run();
            }
            void TickTimers()
            {
                foreach (ref var timer in timers.Values)
                {
                    if (--timer.Remaining == 0)
                    {
                        timer.Events++;
                        timer.Remaining = 2;
                    }
                }
            }
            for (int i = 0; i < 20; i++)
            {
                frames.StepFixed();
                TickTimers();
            }
            resumes = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < steps; i++)
            {
                frames.StepFixed();
            }
            double asyncNs = Stopwatch.GetElapsedTime(start).TotalNanoseconds;
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            start = Stopwatch.GetTimestamp();
            for (int i = 0; i < steps; i++)
            {
                TickTimers();
            }
            double syncNs = Stopwatch.GetElapsedTime(start).TotalNanoseconds;
            int measured = resumes;
            frames.StepFixed();
            frames.StepFixed();
            if (measured != size * steps / 2 || operations.Any(t => !t.IsCompletedSuccessfully) ||
                timers.ReadOnlyValues[0].Events != (steps + 20) / 2 || bytes != 0)
            {
                throw new InvalidOperationException($"Timer verification failed: {measured} resumes, {bytes} B.");
            }
            output.WriteLine($"{size} timers: {measured} resumes; async {asyncNs / measured:F3} vs ECS {syncNs / measured:F3} ns/resume; {bytes} B.");
            if (asyncNs <= syncNs)
            {
                crossover ??= size;
            }
        }
        output.WriteLine($"First async crossover: {crossover?.ToString() ?? "none in measured range"}.");
    }
}
