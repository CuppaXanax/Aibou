namespace Aibou.GameTest;

/// <summary>
/// Represents an assertion or timeout failure raised during a deterministic game test run, carrying tick diagnostics and an optional replay artifact.
/// </summary>
public sealed class GameTestFailureException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="GameTestFailureException"/> class.
    /// </summary>
    public GameTestFailureException()
        : base("Game test failed.")
    {
        TestName = string.Empty;
        FailureReason = "Game test failed.";
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="GameTestFailureException"/> class with a specified error message.
    /// </summary>
    /// <param name="message">The message that describes the failure.</param>
    public GameTestFailureException(string message)
        : base(message)
    {
        TestName = string.Empty;
        FailureReason = message ?? string.Empty;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="GameTestFailureException"/> class with a specified error message and inner exception.
    /// </summary>
    /// <param name="message">The message that describes the failure.</param>
    /// <param name="innerException">The exception that caused this failure.</param>
    public GameTestFailureException(string message, Exception innerException)
        : base(message, innerException)
    {
        TestName = string.Empty;
        FailureReason = message ?? string.Empty;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="GameTestFailureException"/> class with structured game test failure metadata.
    /// </summary>
    /// <param name="testName">The name of the failing game test.</param>
    /// <param name="failedAtTick">The simulation tick at which the failure occurred.</param>
    /// <param name="failureReason">The human-readable failure reason.</param>
    /// <param name="replayArtifact">The optional captured replay artifact for post-mortem inspection.</param>
    public GameTestFailureException(
        string testName,
        int failedAtTick,
        string failureReason,
        GameTestReplayArtifact? replayArtifact = null)
        : base($"GameTest '{testName}' failed at tick {failedAtTick}: {failureReason}")
    {
        TestName = testName ?? string.Empty;
        FailedAtTick = failedAtTick;
        FailureReason = failureReason ?? string.Empty;
        ReplayArtifact = replayArtifact;
    }

    /// <summary>
    /// Gets the name of the failing game test.
    /// </summary>
    public string TestName { get; }

    /// <summary>
    /// Gets the simulation tick at which the test failed.
    /// </summary>
    public int FailedAtTick { get; }

    /// <summary>
    /// Gets the human-readable reason describing why the test failed.
    /// </summary>
    public string FailureReason { get; }

    /// <summary>
    /// Gets the optional replay artifact captured at the point of failure.
    /// </summary>
    public GameTestReplayArtifact? ReplayArtifact { get; }
}
