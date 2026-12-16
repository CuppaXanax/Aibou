namespace Aibou.Cinematics.Animation;

/// <summary>Source-time remapping and easing applied within a sequence clip.</summary>
public readonly struct SequenceClipTiming
{
    /// <summary>Creates default linear timing over the full source range.</summary>
    public SequenceClipTiming()
        : this(0f, 1f)
    {
    }

    /// <summary>Creates clip timing from normalized source-time bounds.</summary>
    public SequenceClipTiming(float sourceStart, float sourceEnd, SequenceEasing easing = SequenceEasing.Linear)
    {
        if (!float.IsFinite(sourceStart) || !float.IsFinite(sourceEnd) ||
            sourceStart < 0f || sourceEnd <= sourceStart || sourceEnd > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceStart), "Source bounds must be finite, ordered, and within [0, 1].");
        }
        if (!Enum.IsDefined(easing))
        {
            throw new ArgumentOutOfRangeException(nameof(easing));
        }

        SourceStart = sourceStart;
        SourceEnd = sourceEnd;
        Easing = easing;
    }

    /// <summary>Gets the normalized source-time start.</summary>
    public float SourceStart { get; }

    /// <summary>Gets the normalized source-time end.</summary>
    public float SourceEnd { get; }

    /// <summary>Gets the progress easing function.</summary>
    public SequenceEasing Easing { get; }

    internal float Map(float progress, float sourceDuration)
    {
        float eased = Math.Clamp(progress, 0f, 1f);
        eased = Easing switch
        {
            SequenceEasing.Linear => eased,
            SequenceEasing.EaseInQuad => eased * eased,
            SequenceEasing.EaseOutQuad => eased * (2f - eased),
            SequenceEasing.EaseInOutQuad => eased < 0.5f ? 2f * eased * eased : 1f - MathF.Pow(-2f * eased + 2f, 2f) / 2f,
            SequenceEasing.SmoothStep => eased * eased * (3f - 2f * eased),
            _ => throw new InvalidOperationException("Unknown sequence easing mode.")
        };
        return (SourceStart + (SourceEnd - SourceStart) * eased) * sourceDuration;
    }
}

