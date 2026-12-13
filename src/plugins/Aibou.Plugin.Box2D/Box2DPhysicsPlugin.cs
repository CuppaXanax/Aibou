using Aibou.Core.Hosting;
using Aibou.Physics;

namespace Aibou.Plugin.Box2D;

/// <summary>
/// Registers Box2D v3 (<see cref="Box2DPhysicsWorld2D"/>) as the active <see cref="IPhysicsWorld2D"/> implementation.
/// </summary>
public sealed class Box2DPhysicsPlugin : IAibouPlugin
{
    /// <summary>Gets the name.</summary>
    public string Name => "Aibou.Plugin.Box2D";

    /// <summary>Performs the configure operation.</summary>
    public void Configure(AibouHostBuilder builder)
    {
        builder.AddSingleton<IPhysicsWorld2D>(_ => new Box2DPhysicsWorld2D());
    }
}
