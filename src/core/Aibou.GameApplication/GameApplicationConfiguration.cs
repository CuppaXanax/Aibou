namespace Aibou.GameApplication;

/// <summary>
/// Startup-only configuration snapshot used while composing a game application. These values
/// cannot be changed live; the simulation clock is derived from the two timing values at build time.
/// </summary>
public sealed class GameApplicationConfiguration
{
    /// <summary>Gets or sets the application name. This setting is immutable after build.</summary>
    public string Name { get; set; } = "Aibou Game";
    /// <summary>Gets or sets the fixed frame interval in seconds. Recreate the application to change it.</summary>
    public double FixedDeltaTimeSeconds { get; set; } = 1.0 / 60.0;
    /// <summary>
    /// Gets or sets the simulation delta limit in seconds. Recreate the application to change it;
    /// wall and network clocks remain unclamped.
    /// </summary>
    public double MaxDeltaTimeSeconds { get; set; } = 0.1;

    internal GameApplicationConfiguration Clone() => new()
    {
        Name = Name,
        FixedDeltaTimeSeconds = FixedDeltaTimeSeconds,
        MaxDeltaTimeSeconds = MaxDeltaTimeSeconds
    };

    /// <summary>Validates the startup configuration and throws when a value or combination is invalid.</summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            throw new InvalidOperationException("Game application name must not be empty.");
        }

        if (!float.IsFinite((float)FixedDeltaTimeSeconds) || (float)FixedDeltaTimeSeconds <= 0)
        {
            throw new InvalidOperationException("FixedDeltaTimeSeconds must be finite and greater than zero.");
        }

        if (!float.IsFinite((float)MaxDeltaTimeSeconds) || (float)MaxDeltaTimeSeconds <= 0)
        {
            throw new InvalidOperationException("MaxDeltaTimeSeconds must be finite and greater than zero.");
        }

        if (MaxDeltaTimeSeconds < FixedDeltaTimeSeconds)
        {
            throw new InvalidOperationException("MaxDeltaTimeSeconds must be at least FixedDeltaTimeSeconds.");
        }
    }
}
