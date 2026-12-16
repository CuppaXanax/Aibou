namespace Aibou.Animation.MotionCapture;

/// <summary>A named event marker at an absolute session tick.</summary>
public readonly record struct CaptureMarker(long TimestampTicks, string Name, string Value)
{
    /// <summary>Creates a validated marker.</summary>
    public static CaptureMarker Create(long timestampTicks, string name, string value = "")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);
        return new CaptureMarker(timestampTicks, name, value);
    }
}
