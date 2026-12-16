namespace Aibou.GameTest;

/// <summary>
/// Classifies a step inside a <see cref="GameScenario"/> following Given / When / Then BDD structure.
/// </summary>
public enum GameScenarioStepKind
{
    /// <summary>Arranges initial world, actor, or subsystem state.</summary>
    Given = 0,

    /// <summary>Performs player actions, inputs, or simulation advances.</summary>
    When = 1,

    /// <summary>Asserts expected gameplay, physics, audio, or visual outcomes.</summary>
    Then = 2,
}
