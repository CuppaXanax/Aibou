namespace Aibou.Core.Time;

/// <summary>
/// The random source for gameplay. Its sequence depends only on <see cref="Seed"/>, so a session replay reproduces every roll.
/// Use it instead of <see cref="Random"/> for anything that affects simulation, and only from the simulation thread.
/// </summary>
/// <remarks>Implements PCG32 (XSH-RR), so sequences do not change between .NET versions. Not suitable for cryptography.</remarks>
public sealed class SimulationRandom
{
    private const ulong Multiplier = 6364136223846793005;
    private const ulong Increment = 1442695040888963407;
    private ulong _state;

    /// <summary>Initializes a sequence from <paramref name="seed"/>.</summary>
    public SimulationRandom(int seed)
    {
        Seed = seed;
        _state = unchecked((uint)seed + Increment);
        NextUInt32();
    }

    /// <summary>Gets the seed that started this sequence.</summary>
    public int Seed { get; }

    /// <summary>Returns the next uniformly distributed 32-bit value.</summary>
    public uint NextUInt32()
    {
        unchecked
        {
            ulong old = _state;
            _state = old * Multiplier + Increment;
            uint shifted = (uint)(((old >> 18) ^ old) >> 27);
            return uint.RotateRight(shifted, (int)(old >> 59));
        }
    }

    /// <summary>Returns a value in [0, <paramref name="maxExclusive"/>).</summary>
    public int Next(int maxExclusive)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxExclusive);
        return (int)NextBelow((uint)maxExclusive);
    }

    /// <summary>Returns a value in [<paramref name="minInclusive"/>, <paramref name="maxExclusive"/>).</summary>
    public int Next(int minInclusive, int maxExclusive)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(minInclusive, maxExclusive);
        return (int)(minInclusive + NextBelow((uint)((long)maxExclusive - minInclusive)));
    }

    /// <summary>Returns a value in [0, 1).</summary>
    public float NextSingle() => (NextUInt32() >> 8) * (1f / (1 << 24));

    private long NextBelow(uint bound)
    {
        // Reject the short first interval so every result is equally likely.
        uint threshold = unchecked(0u - bound) % bound;
        uint value;
        do
        {
            value = NextUInt32();
        }
        while (value < threshold);
        return value % bound;
    }
}
