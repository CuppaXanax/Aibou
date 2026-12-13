using System.Numerics;
using Aibou.Input;
using Aibou.Networking;
using Aibou.World;
using Aibou.World.Networking;

namespace Aibou.GameTest.World;

/// <summary>
/// Wraps a simulated multiplayer client's isolated <see cref="EntityWorld"/>, <see cref="ReplicationManager"/>, <see cref="InProcessNetTransport"/>, and virtual input state.
/// </summary>
public sealed class MultiplayerClientHandle : IDisposable
{
    private bool _disposed;

    internal MultiplayerClientHandle(
        int clientIndex,
        EntityWorld world,
        ReplicationManager replication,
        InProcessNetTransport transport)
    {
        ClientIndex = clientIndex;
        World = world;
        Replication = replication;
        Transport = transport;
        RawInput = new SimulatedInputState();
        Input = new InputManager();
    }

    /// <summary>
    /// Gets the zero-based index of this client within the owning <see cref="MultiplayerGameTestFixture"/>.
    /// </summary>
    public int ClientIndex { get; }

    /// <summary>
    /// Gets this client's isolated <see cref="EntityWorld"/>.
    /// </summary>
    public EntityWorld World { get; }

    /// <summary>
    /// Gets this client's <see cref="ReplicationManager"/>.
    /// </summary>
    public ReplicationManager Replication { get; }

    /// <summary>
    /// Gets this client's <see cref="InProcessNetTransport"/> endpoint.
    /// </summary>
    public InProcessNetTransport Transport { get; }

    /// <summary>
    /// Gets this client's virtual hardware input state.
    /// </summary>
    public SimulatedInputState RawInput { get; }

    /// <summary>
    /// Gets this client's <see cref="InputManager"/> evaluated on every tick.
    /// </summary>
    public InputManager Input { get; }

    /// <summary>
    /// Attempts to resolve a server-assigned <see cref="NetEntityId"/> to this client's local <see cref="EntityId"/>.
    /// </summary>
    /// <param name="netId">The replicated network entity identifier.</param>
    /// <param name="localId">When this method returns <see langword="true"/>, contains this client's local <see cref="EntityId"/>.</param>
    /// <returns><see langword="true"/> if the entity is currently replicated on this client; otherwise, <see langword="false"/>.</returns>
    public bool TryFindLocalEntity(NetEntityId netId, out EntityId localId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return Replication.EntityMap.TryGetEntity(netId, out localId) && World.IsAlive(localId);
    }

    /// <summary>
    /// Gets the 3D position of a live entity in this client's world, preferring <see cref="NetTransform3D"/> when present.
    /// </summary>
    /// <param name="id">The client-local entity identifier.</param>
    /// <returns>The entity's 3D position.</returns>
    public Vector3 GetPosition(EntityId id)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!World.IsAlive(id))
        {
            throw new InvalidOperationException($"Entity {id} is not alive on Client{ClientIndex}.");
        }

        ComponentTable<NetTransform3D> netTransforms = World.Table<NetTransform3D>();
        if (netTransforms.Has(id))
        {
            return netTransforms.GetRef(id).Position;
        }

        return World.HasTransforms3D
            ? World.Transforms.GetPositionRef(id.SlotIndex)
            : Vector3.Zero;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Transport.Dispose();
        World.Dispose();
    }
}
