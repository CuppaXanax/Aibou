using Aibou.Core.Hosting;
using Aibou.Physics;

namespace Aibou.Plugin.Jolt;

/// <summary>
/// Registers Jolt Physics (<see cref="JoltPhysicsWorld3D"/>) as the active <see cref="IPhysicsWorld3D"/> implementation.
/// </summary>
public sealed class JoltPhysicsPlugin : IAibouPlugin
{
    /// <summary>Gets the name.</summary>
    public string Name => "Aibou.Plugin.Jolt";

    /// <summary>Performs the configure operation.</summary>
    public void Configure(AibouHostBuilder builder)
    {
        builder.AddSingleton<IPhysicsWorld3D>(_ => new JoltPhysicsWorld3D());
    }
}
