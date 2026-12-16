using Aibou.Core.Time;

namespace Aibou.Media;

/// <summary>Absolute presentation timestamp and positive duration on an explicit clock.</summary>
public readonly record struct MediaTimestamp
{
    /// <summary>Creates a timestamp with signed presentation ticks and a positive duration.</summary>
    public MediaTimestamp(long presentationTicks, long durationTicks, FrameRate rate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(durationTicks);

        if (rate.Numerator <= 0 || rate.Denominator <= 0)
        {
            throw new ArgumentException("A valid timestamp rate is required.", nameof(rate));
        }

        PresentationTicks = presentationTicks;
        DurationTicks = durationTicks;
        Rate = rate;
    }

    /// <summary>Gets the signed presentation boundary in <see cref="Rate"/> ticks.</summary>
    public long PresentationTicks { get; }

    /// <summary>Gets the positive duration in <see cref="Rate"/> ticks.</summary>
    public long DurationTicks { get; }

    /// <summary>Gets the clock rate for presentation and duration ticks.</summary>
    public FrameRate Rate { get; }

    /// <summary>Converts the absolute presentation boundary to another clock using floor rounding.</summary>
    public long ConvertPresentationFloor(FrameRate destination) => Rate.ConvertFloor(PresentationTicks, destination);

    /// <summary>Converts the absolute end boundary to another clock using floor rounding.</summary>
    public long ConvertEndFloor(FrameRate destination) =>
        Rate.ConvertFloor(checked(PresentationTicks + DurationTicks), destination);

    /// <summary>Gets the duration in destination ticks by converting absolute boundaries.</summary>
    public long ConvertDurationFloor(FrameRate destination) =>
        checked(ConvertEndFloor(destination) - ConvertPresentationFloor(destination));
}
