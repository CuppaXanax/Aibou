namespace Aibou.Animation.MotionCapture;

/// <summary>A named finite scalar channel such as a facial expression or tracked parameter.</summary>
public readonly record struct CaptureScalarChannel(string Name, float Value)
{
    /// <summary>Creates a validated scalar channel.</summary>
    public static CaptureScalarChannel Create(string name, float value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!float.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        return new CaptureScalarChannel(name, value);
    }
}
