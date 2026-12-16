using System.Diagnostics;
using Aibou.Core.Hosting;

namespace Aibou.Core.Diagnostics;

/// <summary>
/// Statically provisioned ring-buffer frame profiler.
/// Records CPU frame time, per-thread managed allocations, and GC counts with zero steady-state allocations.
/// </summary>
public sealed class FrameProfiler
{
    private readonly FrameSample[] _samples;
    private int _writeIndex;
    private int _count;

    /// <summary>Initializes a new instance of <see cref="FrameProfiler"/>.</summary>
    public FrameProfiler(int capacity = 4096)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _samples = new FrameSample[capacity];
    }

    /// <summary>Records a frame timing sample for the named scope.</summary>
    public void Record(in FrameSample sample)
    {
        _samples[_writeIndex] = sample;
        _writeIndex = (_writeIndex + 1) % _samples.Length;
        if (_count < _samples.Length)
        {
            _count++;
        }
    }

    /// <summary>Resets the current state.</summary>
    public void Reset()
    {
        _writeIndex = 0;
        _count = 0;
    }

    /// <summary>Computes aggregate timing and frame statistics from the recorded samples.</summary>
    public ProfilerSummary ComputeSummary(int warmupFramesToSkip = 10)
    {
        if (_count == 0)
        {
            return default;
        }

        int skip = System.Math.Min(warmupFramesToSkip, System.Math.Max(0, _count - 1));
        int validCount = _count - skip;
        var times = new double[validCount];
        double sum = 0;
        long totalAlloc = 0;
        long maxSteadyAlloc = 0;
        int g0 = 0, g1 = 0, g2 = 0;

        int startIdx = _count == _samples.Length ? _writeIndex : 0;
        for (int i = 0; i < validCount; i++)
        {
            var s = _samples[(startIdx + skip + i) % _samples.Length];
            times[i] = s.CpuFrameMs;
            sum += s.CpuFrameMs;
            totalAlloc += s.ManagedAllocatedBytes;
            if (s.ManagedAllocatedBytes > maxSteadyAlloc)
            {
                maxSteadyAlloc = s.ManagedAllocatedBytes;
            }

            g0 += s.Gen0Delta;
            g1 += s.Gen1Delta;
            g2 += s.Gen2Delta;
        }

        Array.Sort(times);
        double Percentile(double p)
        {
            int idx = (int)System.Math.Clamp(System.Math.Ceiling(p * validCount) - 1, 0, validCount - 1);
            return times[idx];
        }

        return new ProfilerSummary(
            validCount,
            sum / validCount,
            Percentile(0.50),
            Percentile(0.95),
            Percentile(0.99),
            times[^1],
            totalAlloc,
            maxSteadyAlloc,
            g0, g1, g2);
    }
}
