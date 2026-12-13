namespace Aibou.GameTest;

/// <summary>
/// Marks a test method with deterministic simulation configuration for isolated gameplay, level, or multiplayer test execution.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class GameTestAttribute : Attribute
{
    /// <summary>
    /// Gets or sets the optional content URI of a level fixture to load before running the test.
    /// </summary>
    public string? LevelUri { get; set; }

    /// <summary>
    /// Gets or sets the maximum number of simulation ticks allowed before the test times out. Defaults to 600.
    /// </summary>
    public int TimeoutTicks { get; set; } = 600;

    /// <summary>
    /// Gets or sets the fixed simulation timestep in seconds. Defaults to <c>1f / 60f</c>.
    /// </summary>
    public float FixedDeltaTime { get; set; } = 1f / 60f;

    /// <summary>
    /// Gets or sets the number of simulated multiplayer clients to attach. Defaults to 0 (single-world test).
    /// </summary>
    public int Clients { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the test runs with an authoritative dedicated server host.
    /// </summary>
    public bool DedicatedServer { get; set; }

    /// <summary>
    /// Gets or sets the deterministic random seed for simulation and network conditioning. Defaults to 1337.
    /// </summary>
    public int Seed { get; set; } = 1337;
}
