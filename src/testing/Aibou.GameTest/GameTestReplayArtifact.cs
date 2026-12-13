namespace Aibou.GameTest;

/// <summary>
/// Represents a serializable <c>.aiboureplay.json</c> artifact containing deterministic test metadata, timeline events, recorded input actions, and captured entity snapshots.
/// </summary>
public sealed class GameTestReplayArtifact
{
    /// <summary>
    /// Gets or sets the replay schema version. Defaults to 1.
    /// </summary>
    public int Version { get; set; } = 1;

    /// <summary>
    /// Gets or sets the logical name of the executed test.
    /// </summary>
    public string TestName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the deterministic seed used during the test run.
    /// </summary>
    public int Seed { get; set; } = 1337;

    /// <summary>
    /// Gets or sets the fixed simulation timestep in seconds.
    /// </summary>
    public float FixedDeltaTime { get; set; } = 1f / 60f;

    /// <summary>
    /// Gets or sets a value indicating whether the test passed.
    /// </summary>
    public bool Passed { get; set; }

    /// <summary>
    /// Gets or sets the total number of simulation ticks executed.
    /// </summary>
    public int TotalTicks { get; set; }

    /// <summary>
    /// Gets or sets the failure reason when <see cref="Passed"/> is <see langword="false"/>.
    /// </summary>
    public string? FailureMessage { get; set; }

    /// <summary>
    /// Gets or sets the chronological list of timeline events recorded during the test.
    /// </summary>
    public List<GameTestTimelineEvent> Timeline { get; set; } = [];

    /// <summary>
    /// Gets or sets the recorded input commands issued during the test.
    /// </summary>
    public List<GameTestInputRecord> Inputs { get; set; } = [];

    /// <summary>
    /// Gets or sets the captured entity position snapshots recorded during or at the end of the test.
    /// </summary>
    public List<GameTestEntitySnapshot> EntitySnapshots { get; set; } = [];
}
