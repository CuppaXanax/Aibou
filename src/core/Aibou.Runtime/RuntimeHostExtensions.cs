using Aibou.Core.Hosting;
using Aibou.Core.Time;

namespace Aibou.Runtime;

/// <summary>
/// Registers runtime application services (<see cref="GameClock"/>, <see cref="IAppLifecycle"/>, and <see cref="SceneStack"/>).
/// </summary>
public static class RuntimeHostExtensions
{
    /// <summary>
    /// Registers <see cref="GameClock"/>, <see cref="IAppLifecycle"/>, and <see cref="SceneStack"/> with the host builder.
    /// </summary>
    public static AibouHostBuilder AddRuntime(this AibouHostBuilder builder)
    {
        builder.AddSingleton(sp => new GameClock(sp.GetRequiredService<SimulationClock>()));
        builder.AddSingleton<IAppLifecycle>(_ => new AppLifecycle());
        builder.AddSubsystem(sp => new SceneStack(
            sp.GetRequiredService<GameClock>(),
            sp.GetRequiredService<IAppLifecycle>()));
        return builder;
    }
}
