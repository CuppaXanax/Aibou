namespace Aibou.GameApplication;

/// <summary>Mutable configuration used while composing a game application.</summary>
public sealed class GameApplicationConfiguration
{
    /// <summary>Gets or sets the application name.</summary>
    public string Name { get; set; } = "Aibou Game";
    /// <summary>Gets or sets the fixed frame interval used by <see cref="GameApplication.Run"/>.</summary>
    public double FixedDeltaTimeSeconds { get; set; } = 1.0 / 60.0;
    /// <summary>Gets or sets the simulation delta limit in seconds. Wall and network clocks remain unclamped.</summary>
    public double MaxDeltaTimeSeconds { get; set; } = 0.1;

    internal GameApplicationConfiguration Clone() => new()
    {
        Name = Name,
        FixedDeltaTimeSeconds = FixedDeltaTimeSeconds,
        MaxDeltaTimeSeconds = MaxDeltaTimeSeconds
    };

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Name))
            throw new InvalidOperationException("Game application name must not be empty.");
        if (!float.IsFinite((float)FixedDeltaTimeSeconds) || (float)FixedDeltaTimeSeconds <= 0)
            throw new InvalidOperationException("FixedDeltaTimeSeconds must be finite and greater than zero.");
        if (!float.IsFinite((float)MaxDeltaTimeSeconds) || (float)MaxDeltaTimeSeconds <= 0)
            throw new InvalidOperationException("MaxDeltaTimeSeconds must be finite and greater than zero.");
        if (MaxDeltaTimeSeconds < FixedDeltaTimeSeconds)
            throw new InvalidOperationException("MaxDeltaTimeSeconds must be at least FixedDeltaTimeSeconds.");
    }
}
