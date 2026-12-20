using System.Diagnostics;

namespace Aibou.Benchmarks.GameplayGc;

internal readonly record struct TickSample(long Start, long End, long RaidBytes, long PressureBytes,
    long HostBytes, long PauseTicks, ulong Digest, long ScriptBytes = 0);

internal sealed record Distribution(double P50, double P95, double P99, double P999, double Worst)
{
    internal static Distribution Of(double[] values)
    {
        Array.Sort(values);
        double Rank(int permille) => values[(int)(((long)values.Length * permille + 999) / 1000) - 1];
        return new(Rank(500), Rank(950), Rank(990), Rank(999), values[^1]);
    }
}

internal sealed record GameplayMetrics(Distribution WorkMs, Distribution? ScheduledCompletionMs,
    int? MissedDeadlines, int? LongestMissStreak, int OverBudgetWork, double ElapsedSeconds,
    double RaidBytesPerTick, double ScriptBytesPerTick, double PressureBytesPerTick, double HostBytesPerTick, double MaxPauseDeltaMs)
{
    internal static long Offset(int tick, int hz) => (long)tick * Stopwatch.Frequency / hz;

    internal static GameplayMetrics Calculate(TickSample[] samples, int hz, bool paced)
    {
        double[] work = new double[samples.Length];
        double[]? completion = paced ? new double[samples.Length] : null;
        int missed = 0, streak = 0, longest = 0, overBudget = 0;
        long raid = 0, scripts = 0, pressure = 0, host = 0, maxPause = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            ref readonly var sample = ref samples[i];
            long duration = sample.End - sample.Start;
            work[i] = Stopwatch.GetElapsedTime(0, duration).TotalMilliseconds;
            if (duration > Offset(1, hz))
            {
                overBudget++;
            }

            if (completion is not null)
            {
                completion[i] = Stopwatch.GetElapsedTime(Offset(i, hz), sample.End).TotalMilliseconds;
                if (sample.End > Offset(i + 1, hz))
                {
                    missed++;
                    longest = Math.Max(longest, ++streak);
                }
                else
                {
                    streak = 0;
                }
            }

            raid += sample.RaidBytes;
            scripts += sample.ScriptBytes;
            pressure += sample.PressureBytes;
            host += sample.HostBytes;
            maxPause = Math.Max(maxPause, sample.PauseTicks);
        }

        double count = samples.Length;
        return new(Distribution.Of(work), completion is null ? null : Distribution.Of(completion),
            paced ? missed : null, paced ? longest : null, overBudget,
            samples[^1].End / (double)Stopwatch.Frequency, raid / count, scripts / count, pressure / count, host / count,
            TimeSpan.FromTicks(maxPause).TotalMilliseconds);
    }
}
