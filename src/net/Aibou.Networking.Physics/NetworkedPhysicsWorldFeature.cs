using Aibou.Core.Hosting;
using Aibou.Physics;
using Aibou.World;
using Aibou.World.Networking;

namespace Aibou.Networking.Physics;

internal sealed class NetworkedPhysicsWorldFeature : IWorldFeature
{
    private readonly ReplicationRole _role;
    private readonly NetBodyStateSerializer _serializer;
    private readonly bool _quantizeOnServer;

    public NetworkedPhysicsWorldFeature(
        ReplicationRole role,
        NetBodyStateSerializer serializer,
        bool quantizeOnServer)
    {
        _role = role;
        _serializer = serializer;
        _quantizeOnServer = quantizeOnServer;
    }

    public void Configure(EntityWorld world, IAibouServiceProvider services)
    {
        IPhysicsWorld3D? physics = services.GetService<IPhysicsWorld3D>();
        if (physics is null)
        {
            return;
        }

        world.UseNetworkedPhysics(physics, _role, _serializer, _quantizeOnServer);
    }
}
