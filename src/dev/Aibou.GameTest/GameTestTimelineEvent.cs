namespace Aibou.GameTest;

/// <summary>
/// Represents a timestamped diagnostic event recorded on a specific simulation tick during a game test run.
/// </summary>
/// <param name="Tick">The integer simulation tick when the event occurred.</param>
/// <param name="Category">The logical category of the event (for example <c>Input</c>, <c>Assert</c>, or <c>Failure</c>).</param>
/// <param name="Message">The human-readable description of the event.</param>
public readonly record struct GameTestTimelineEvent(int Tick, string Category, string Message);
