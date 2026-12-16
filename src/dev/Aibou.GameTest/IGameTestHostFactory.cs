using Aibou.Core.Hosting;

namespace Aibou.GameTest;

/// <summary>
/// Backend-agnostic factory for constructing an <see cref="IAibouHost"/> in <see cref="GameTestRunMode.Headless"/>,
/// <see cref="GameTestRunMode.Offscreen"/>, or <see cref="GameTestRunMode.Windowed"/> mode so gameplay scenarios
/// stay completely decoupled from platform and graphics backends.
/// </summary>
public interface IGameTestHostFactory
{
    /// <summary>
    /// Creates an initialized (unstarted) host for the requested <paramref name="mode"/> and viewport dimensions.
    /// </summary>
    /// <param name="mode">Execution mode (headless, offscreen GPU, or interactive window).</param>
    /// <param name="width">Viewport width in pixels.</param>
    /// <param name="height">Viewport height in pixels.</param>
    /// <param name="configure">Optional scenario-specific service and subsystem configuration.</param>
    /// <returns>The constructed host ready for <see cref="IAibouHost.Start"/>.</returns>
    IAibouHost CreateHost(GameTestRunMode mode, uint width = 1280, uint height = 720, Action<AibouHostBuilder>? configure = null);
}
