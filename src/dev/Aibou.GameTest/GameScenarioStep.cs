namespace Aibou.GameTest;

/// <summary>
/// Represents a single named <see cref="GameScenarioStepKind"/> step in a <see cref="GameScenario"/>.
/// </summary>
/// <param name="Kind">Whether this step is a Given, When, or Then phase.</param>
/// <param name="Description">Human-readable player-centric description of the step.</param>
/// <param name="Action">Action executed against the active <see cref="GameTestContext"/>.</param>
public sealed record GameScenarioStep(GameScenarioStepKind Kind, string Description, Action<GameTestContext> Action);
