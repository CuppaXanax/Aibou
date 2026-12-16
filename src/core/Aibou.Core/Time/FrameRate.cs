namespace Aibou.Core.Time;

/// <summary>Reduced positive ticks per second for frames, device ticks or audio samples. The default value is invalid.</summary>
public readonly record struct FrameRate
{
    /// <summary>Creates a rate from positive tick and second counts.</summary>
    public FrameRate(int numerator, int denominator = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(numerator);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(denominator);
        int a = numerator;
        int b = denominator;
        while (b != 0)
        {
            (a, b) = (b, a % b);
        }

        Numerator = numerator / a;
        Denominator = denominator / a;
    }

    /// <summary>Ticks in the reduced period.</summary>
    public int Numerator { get; }

    /// <summary>Seconds in the reduced period.</summary>
    public int Denominator { get; }

    /// <summary>Converts an absolute tick boundary to destination ticks, rounding toward negative infinity.</summary>
    /// <exception cref="InvalidOperationException">The source rate is uninitialized.</exception>
    /// <exception cref="ArgumentException">The destination rate is uninitialized.</exception>
    /// <exception cref="OverflowException">The converted boundary does not fit a signed 64-bit tick.</exception>
    public long ConvertFloor(long ticks, FrameRate destination)
    {
        if (Numerator == 0)
        {
            throw new InvalidOperationException("The source rate is uninitialized.");
        }

        if (destination.Numerator == 0)
        {
            throw new ArgumentException("The destination rate is uninitialized.", nameof(destination));
        }

        Int128 scaled = (Int128)ticks * Denominator * destination.Numerator;
        long divisor = (long)Numerator * destination.Denominator;
        (Int128 quotient, Int128 remainder) = Int128.DivRem(scaled, divisor);
        return checked((long)(remainder < 0 ? quotient - 1 : quotient));
    }
}
