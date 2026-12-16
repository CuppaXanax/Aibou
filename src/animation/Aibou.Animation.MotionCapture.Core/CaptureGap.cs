namespace Aibou.Animation.MotionCapture;

/// <summary>A known interval where a source stream lost or omitted capture data.</summary>
public readonly record struct CaptureGap(string StreamId, long StartTicks, long EndTicks)
{
    /// <summary>Creates a validated gap interval.</summary>
    public static CaptureGap Create(string streamId, long startTicks, long endTicks)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(streamId);
        ArgumentOutOfRangeException.ThrowIfLessThan(endTicks, startTicks, nameof(endTicks));

        return new CaptureGap(streamId, startTicks, endTicks);
    }
}
