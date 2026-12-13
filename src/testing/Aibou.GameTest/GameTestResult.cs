namespace Aibou.GameTest;

/// <summary>
/// Represents the outcome and execution telemetry of a single game test run.
/// </summary>
public sealed class GameTestResult
{
    /// <summary>
    /// Initializes a new instance of the <see cref="GameTestResult"/> class.
    /// </summary>
    /// <param name="testName">The logical name of the executed test.</param>
    /// <param name="passed"><see langword="true"/> if the test passed; otherwise, <see langword="false"/>.</param>
    /// <param name="ticksExecuted">The total number of simulation ticks executed.</param>
    /// <param name="elapsedMilliseconds">The wall-clock duration of the test in milliseconds.</param>
    /// <param name="failureMessage">The optional failure message when <paramref name="passed"/> is <see langword="false"/>.</param>
    /// <param name="replay">The optional replay artifact captured for the test run.</param>
    public GameTestResult(
        string testName,
        bool passed,
        int ticksExecuted,
        double elapsedMilliseconds,
        string? failureMessage = null,
        GameTestReplayArtifact? replay = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(testName);
        ArgumentOutOfRangeException.ThrowIfNegative(ticksExecuted);
        ArgumentOutOfRangeException.ThrowIfNegative(elapsedMilliseconds);

        TestName = testName;
        Passed = passed;
        TicksExecuted = ticksExecuted;
        ElapsedMilliseconds = elapsedMilliseconds;
        FailureMessage = failureMessage;
        Replay = replay;
    }

    /// <summary>
    /// Gets the logical name of the executed test.
    /// </summary>
    public string TestName { get; }

    /// <summary>
    /// Gets a value indicating whether the test passed.
    /// </summary>
    public bool Passed { get; }

    /// <summary>
    /// Gets the total number of simulation ticks executed.
    /// </summary>
    public int TicksExecuted { get; }

    /// <summary>
    /// Gets the wall-clock duration of the test in milliseconds.
    /// </summary>
    public double ElapsedMilliseconds { get; }

    /// <summary>
    /// Gets the optional failure message when <see cref="Passed"/> is <see langword="false"/>.
    /// </summary>
    public string? FailureMessage { get; }

    /// <summary>
    /// Gets the optional replay artifact captured for the test run.
    /// </summary>
    public GameTestReplayArtifact? Replay { get; }
}
