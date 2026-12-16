namespace Aibou.GameTest;

/// <summary>
/// Selects how a <see cref="GameScenario"/> host is created and executed across CI and interactive debugging.
/// </summary>
public enum GameTestRunMode
{
    /// <summary>Simulation-only execution without GPU rendering or OS window creation.</summary>
    Headless = 0,

    /// <summary>Full GPU rendering into an offscreen backbuffer suitable for CI readback and visual assertions.</summary>
    Offscreen = 1,

    /// <summary>Interactive OS window with live swap-chain presentation for human inspection and debugging.</summary>
    Windowed = 2,
}
