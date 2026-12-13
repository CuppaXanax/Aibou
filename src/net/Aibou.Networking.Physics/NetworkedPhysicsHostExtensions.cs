using Aibou.Core.Hosting;
using Aibou.Physics;
using Aibou.World;
using Aibou.World.Networking;

namespace Aibou.Networking.Physics;

/// <summary>
/// Provides <see cref="AibouHostBuilder"/> and <see cref="EntityWorld"/> extension methods for registering networked 3D physics state capture, application, and smooth <see cref="Aibou.World.Components.RenderPoseOffset"/> error decay.
/// </summary>
public static class NetworkedPhysicsHostExtensions
{
    /// <summary>
    /// Registers <see cref="NetBodyStateSerializer"/> and the appropriate <see cref="PhysicsReplicationCaptureSystem"/> (server) or <see cref="PhysicsReplicationApplySystem"/> (client) world feature on <paramref name="builder"/>.
    /// </summary>
    public static AibouHostBuilder AddNetworkedPhysics(
        this AibouHostBuilder builder,
        ReplicationRole role,
        NetBodyStateSerializer? serializer = null,
        bool quantizeOnServer = false)
    {
        ArgumentNullException.ThrowIfNull(builder);

        NetBodyStateSerializer resolved = serializer ?? new NetBodyStateSerializer();
        builder.AddSingleton(resolved);
        builder.AddSingleton<IWorldFeature>(_ => new NetworkedPhysicsWorldFeature(role, resolved, quantizeOnServer));
        return builder;
    }

    /// <summary>
    /// Registers networked 3D physics replication systems on <paramref name="world"/> in the correct <see cref="TickPhase.FixedPhysics"/> order relative to <see cref="Physics3DSyncSystem"/>.
    /// On the server, registers <see cref="PhysicsReplicationCaptureSystem"/> after physics sync; on the client, registers <see cref="PhysicsReplicationApplySystem"/>.
    /// </summary>
    public static void UseNetworkedPhysics(
        this EntityWorld world,
        IPhysicsWorld3D physics,
        ReplicationRole role,
        NetBodyStateSerializer? serializer = null,
        bool quantizeOnServer = false)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(physics);

        if (role == ReplicationRole.Server)
        {
            world.AddSystem(new PhysicsReplicationCaptureSystem(physics, serializer, quantizeOnServer));
        }
        else
        {
            world.AddSystem(new PhysicsReplicationApplySystem(physics));
        }
    }
}
