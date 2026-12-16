using Aibou.Core.Time;

namespace Aibou.Animation.MotionCapture;

/// <summary>Thread-safe capture timestamp cadence and reorder diagnostics.</summary>
public sealed class CaptureTimingDiagnostics
{
    private readonly object _gate = new();
    private readonly double _nominalIntervalTicks;
    private long _sampleCount;
    private long _reorderedSampleCount;
    private long _duplicateTimestampCount;
    private long _jitterSampleCount;
    private long _latestTimestamp;
    private double _totalAbsoluteJitterTicks;
    private double _maximumAbsoluteJitterTicks;
    private bool _hasTimestamp;

    /// <summary>Creates diagnostics using the expected sample rate and session tick rate.</summary>
    public CaptureTimingDiagnostics(FrameRate sessionTimebase, FrameRate nominalCaptureRate)
    {
        if (sessionTimebase.Numerator <= 0)
        {
            throw new ArgumentException("The session timebase must be initialized.", nameof(sessionTimebase));
        }

        if (nominalCaptureRate.Numerator <= 0)
        {
            throw new ArgumentException("The nominal capture rate must be initialized.", nameof(nominalCaptureRate));
        }

        _nominalIntervalTicks =
            (double)sessionTimebase.Numerator * nominalCaptureRate.Denominator /
            ((double)sessionTimebase.Denominator * nominalCaptureRate.Numerator);
    }

    /// <summary>Gets the count of timestamps observed.</summary>
    public long SampleCount { get { lock (_gate) { return _sampleCount; } } }
    /// <summary>Gets the count of timestamps older than the latest observed timestamp.</summary>
    public long ReorderedSampleCount { get { lock (_gate) { return _reorderedSampleCount; } } }
    /// <summary>Gets the count of timestamps equal to the latest observed timestamp.</summary>
    public long DuplicateTimestampCount { get { lock (_gate) { return _duplicateTimestampCount; } } }
    /// <summary>Gets the number of monotonic intervals included in jitter statistics.</summary>
    public long JitterSampleCount { get { lock (_gate) { return _jitterSampleCount; } } }
    /// <summary>Gets mean absolute interval deviation in session ticks, excluding reordered and duplicate samples.</summary>
    public double MeanAbsoluteJitterTicks
    {
        get { lock (_gate) { return _jitterSampleCount == 0 ? 0d : _totalAbsoluteJitterTicks / _jitterSampleCount; } }
    }
    /// <summary>Gets maximum absolute interval deviation in session ticks.</summary>
    public double MaximumAbsoluteJitterTicks { get { lock (_gate) { return _maximumAbsoluteJitterTicks; } } }
    /// <summary>Gets the greatest timestamp observed, or zero before the first sample.</summary>
    public long LatestTimestampTicks { get { lock (_gate) { return _latestTimestamp; } } }

    /// <summary>Records an absolute session timestamp.</summary>
    public void Record(long timestampTicks)
    {
        lock (_gate)
        {
            _sampleCount++;
            if (_hasTimestamp)
            {
                if (timestampTicks < _latestTimestamp)
                {
                    _reorderedSampleCount++;
                    return;
                }

                if (timestampTicks == _latestTimestamp)
                {
                    _duplicateTimestampCount++;
                    return;
                }

                double interval = (double)((Int128)timestampTicks - _latestTimestamp);
                double jitter = Math.Abs(interval - _nominalIntervalTicks);
                _totalAbsoluteJitterTicks += jitter;
                _maximumAbsoluteJitterTicks = Math.Max(_maximumAbsoluteJitterTicks, jitter);
                _jitterSampleCount++;
            }

            _latestTimestamp = timestampTicks;
            _hasTimestamp = true;
        }
    }
}
