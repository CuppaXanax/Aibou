using System.Numerics;
using Aibou.Benchmarks.GameplayGc;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Networking;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.World;
using Aibou.World.Networking;

namespace Aibou.Benchmarks;

internal sealed class GameplayRaidScene : IGameplayFrameHost
{
    internal const int MaxActors = 8192;
    private const uint RenderWidth = 1280;
    private const uint RenderHeight = 720;
    private readonly double _stepSeconds;
    private const int PacketsPerRound = 24;
    private const int MaxPointLights = 8;
    private const int MaxVisualHealth = 100;
    private const float MaxWorldCoord = 32.0f;

    private readonly int _actors;
    private readonly EntityWorld _serverWorld;
    private readonly EntityWorld _clientWorld;
    private readonly InProcessNetTransport _serverTransport;
    private readonly InProcessNetTransport _clientTransport;
    private readonly ReplicationManager _serverReplication;
    private readonly ReplicationManager _clientReplication;
    private readonly ComponentTable<RaidActorState> _serverStates;
    private readonly ComponentTable<RaidActorState> _clientStates;
    private readonly EntityId[] _serverEntities;
    private readonly NetEntityId[] _netIds;
    private readonly IAibouHost _host;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213", Justification = "Owned and disposed by the host.")]
    private readonly IRhiDevice _rhi;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213", Justification = "Owned and disposed by the host.")]
    private readonly RendererSubsystem _renderer;
    private readonly RenderScene _scene;
    private readonly AssetHandle<AibouMaterial>[] _healthMaterials;
    private readonly uint[] _actorInstances;
    private readonly byte[] _actorMaterialBands;
    private uint _netTick;
    private bool _disposed;

    internal GameplayRaidScene(int actors, int hz)
    {
        if (actors is < 1 or > MaxActors)
        {
            throw new ArgumentOutOfRangeException(nameof(actors), actors, $"Actor count must be between 1 and {MaxActors}.");
        }

        _actors = actors;
        _stepSeconds = 1.0 / hz;
        int worldCapacity = actors + 16;
        int sceneCapacity = Math.Max(256, actors + 16);
        int maxDraws = Math.Max(1024, sceneCapacity * 6);

        EntityWorld? serverWorld = null;
        EntityWorld? clientWorld = null;
        InProcessNetTransport? serverTransport = null;
        InProcessNetTransport? clientTransport = null;
        IAibouHost? host = null;

        try
        {
            var registry = new NetComponentRegistry();
            registry.Register(new RaidActorStateSerializer());

            serverWorld = new EntityWorld(maxEntities: worldCapacity);
            clientWorld = new EntityWorld(maxEntities: worldCapacity);
            (serverTransport, clientTransport) = InProcessNetTransport.CreatePair(
                ringCapacity: 256,
                poolCapacity: 512,
                maxClients: 1);

            int sentRecordCapacity = Math.Max(4096, (int)BitOperations.RoundUpToPowerOf2((uint)actors * 2));
            var serverReplication = new ReplicationManager(
                ReplicationRole.Server,
                registry,
                maxNetEntities: actors,
                maxLocalEntities: worldCapacity,
                maxConnections: 1,
                maxPacketsPerTick: PacketsPerRound,
                baselineRingDepth: 4,
                maxInScopePerConnection: actors,
                sentPacketRingSize: 128,
                sentRecordRingCapacity: sentRecordCapacity);

            var clientReplication = new ReplicationManager(
                ReplicationRole.Client,
                registry,
                maxNetEntities: actors,
                maxLocalEntities: worldCapacity,
                maxConnections: 1,
                maxPacketsPerTick: 1,
                baselineRingDepth: 4,
                maxInScopePerConnection: actors,
                sentPacketRingSize: 64,
                sentRecordRingCapacity: 1024);

            var serverEntities = new EntityId[actors];
            var netIds = new NetEntityId[actors];
            var serverStates = serverWorld.Table<RaidActorState>();
            var clientStates = clientWorld.Table<RaidActorState>();

            for (int i = 0; i < actors; i++)
            {
                Entity entity = serverWorld.Spawn();
                serverEntities[i] = entity.Id;
                NetEntityId netId = serverReplication.Replicate(entity.Id);
                if (!netId.IsValid)
                {
                    throw new InvalidOperationException($"Failed to register replicated actor {i}.");
                }

                netIds[i] = netId;
                serverStates.Set(entity.Id, default);
            }

            serverReplication.ProcessTransportEvents(serverTransport, serverWorld);
            clientReplication.ProcessTransportEvents(clientTransport, clientWorld);
            if (serverReplication.ActiveConnectionCount != 1 || clientReplication.ActiveConnectionCount != 1)
            {
                throw new InvalidOperationException("In-process replication link failed to establish.");
            }

            host = AibouHostBuilder.Create()
                .UseD3D12Rhi(o =>
                {
                    o.InitialWidth = RenderWidth;
                    o.InitialHeight = RenderHeight;
                })
                .AddContentSystem()
                .AddStandard3DRenderer(o =>
                {
                    o.Width = RenderWidth;
                    o.Height = RenderHeight;
                    o.MaxSceneInstances = sceneCapacity;
                    o.MaxDrawsPerFrame = maxDraws;
                    o.EnableTemporalJitter = false;
                    o.UseGlobalIllumination(false)
                        .UsePostProcessing(bloom: false, fxaa: false);
                })
                .Build();
            host.Start();

            IRhiDevice rhi = host.Services.GetRequiredService<IRhiDevice>();
            RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
            IContentManager content = host.Services.GetRequiredService<IContentManager>();
            RenderScene scene = renderer.Scene;

            scene.Tonemap = TonemapMode.Aces;
            scene.SunLight = DirectionalLight.CreateDefault();
            scene.Camera = CameraState.CreateDefault(RenderWidth, RenderHeight);
            scene.Camera.NearPlane = 0.5f;
            scene.Camera.FarPlane = 400.0f;

            AssetHandle<AibouMesh> boxMesh = content.RegisterMesh(ClusteredLightsDemoRunner.CreateBoxMesh("RaidUnitBox", 1.0f, 1.0f, 1.0f));
            AssetHandle<AibouMaterial> floorMaterial = RegisterMaterial(content, "RaidFloor", new Vector3(0.08f, 0.11f, 0.16f), 0.0f);
            AssetHandle<AibouMaterial>[] healthMaterials =
            [
                RegisterMaterial(content, "RaidActorDown", new Vector3(0.42f, 0.09f, 0.11f), 0.15f),
                RegisterMaterial(content, "RaidActorWounded", new Vector3(0.95f, 0.52f, 0.08f), 0.65f),
                RegisterMaterial(content, "RaidActorHealthy", new Vector3(0.09f, 0.78f, 0.52f), 0.55f),
            ];

            Matrix4x4 floorMatrix = Matrix4x4.CreateScale(MaxWorldCoord * 2.2f, 1.0f, MaxWorldCoord * 2.2f) *
                Matrix4x4.CreateTranslation(0.0f, -0.5f, 0.0f);
            _ = scene.AddInstance(boxMesh, floorMaterial, in floorMatrix);

            var actorInstances = new uint[actors];
            var actorMaterialBands = new byte[actors];
            Matrix4x4 identity = Matrix4x4.Identity;
            for (int i = 0; i < actors; i++)
            {
                actorInstances[i] = scene.AddInstance(boxMesh, healthMaterials[2], in identity);
                actorMaterialBands[i] = 2;
            }

            _serverWorld = serverWorld;
            _clientWorld = clientWorld;
            _serverTransport = serverTransport;
            _clientTransport = clientTransport;
            _serverReplication = serverReplication;
            _clientReplication = clientReplication;
            _serverStates = serverStates;
            _clientStates = clientStates;
            _serverEntities = serverEntities;
            _netIds = netIds;
            _host = host;
            _rhi = rhi;
            _renderer = renderer;
            _scene = scene;
            _healthMaterials = healthMaterials;
            _actorInstances = actorInstances;
            _actorMaterialBands = actorMaterialBands;
        }
        catch
        {
            host?.Dispose();
            clientTransport?.Dispose();
            serverTransport?.Dispose();
            clientWorld?.Dispose();
            serverWorld?.Dispose();
            throw;
        }
    }

    public void Frame(RaidSimulation raid, int tick)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(raid);
        ArgumentOutOfRangeException.ThrowIfNegative(tick);

        for (int i = 0; i < _actors; i++)
        {
            var state = new RaidActorState(raid.Health(i) * MaxVisualHealth / raid.MaxHealth(i), raid.PositionX(i), raid.PositionY(i));
            _serverStates.Set(_serverEntities[i], in state);
        }

        ReplicateAndValidate(tick);
        UpdateSceneFromReplica(tick);

        _host.Tick(_stepSeconds);
        _rhi.WaitIdle();

        if (_renderer.DrawsDroppedLastFrame > 0 || _renderer.DrawCallsLastFrame == 0)
        {
            throw new InvalidOperationException($"Tick {tick}: {_renderer.DrawCallsLastFrame} draws, {_renderer.DrawsDroppedLastFrame} dropped.");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _rhi.WaitIdle();
        }
        finally
        {
            _host.Dispose();
            _clientTransport.Dispose();
            _serverTransport.Dispose();
            _clientWorld.Dispose();
            _serverWorld.Dispose();
        }
    }

    private void ReplicateAndValidate(int tick)
    {
        int maxRounds = ((_actors + 511) / 512) + 4;
        for (int round = 0; round < maxRounds; round++)
        {
            var netTick = new NetTick(++_netTick);
            _serverReplication.FlushTick(_serverWorld, _serverTransport, netTick);
            _clientReplication.ProcessTransportEvents(_clientTransport, _clientWorld);
            _clientReplication.FlushTick(_clientWorld, _clientTransport, netTick);
            _serverReplication.ProcessTransportEvents(_serverTransport, _serverWorld);

            if (_serverReplication.PacketsDropped != 0 || _clientReplication.PacketsDropped != 0)
            {
                throw new InvalidOperationException(
                    $"In-process replication dropped packet(s) on tick {tick} (server={_serverReplication.PacketsDropped}, client={_clientReplication.PacketsDropped}).");
            }

            if (IsReplicaSynced())
            {
                return;
            }
        }

        throw new InvalidOperationException($"Client replica failed to match authoritative state within {maxRounds} round(s) on tick {tick}.");
    }

    private bool IsReplicaSynced()
    {
        if (_clientReplication.ReplicatedEntityCount != _actors)
        {
            return false;
        }

        for (int i = 0; i < _actors; i++)
        {
            if (!_clientReplication.EntityMap.TryGetEntity(_netIds[i], out EntityId localEntity) ||
                !_clientStates.Has(localEntity) ||
                _clientStates.GetRef(localEntity) != _serverStates.GetRef(_serverEntities[i]))
            {
                return false;
            }
        }

        return true;
    }

    private void UpdateSceneFromReplica(int tick)
    {
        float sumX = 0.0f;
        float sumZ = 0.0f;
        int pointLightCount = 0;

        for (int i = 0; i < _actors; i++)
        {
            if (!_clientReplication.EntityMap.TryGetEntity(_netIds[i], out EntityId localEntity) ||
                !_clientStates.Has(localEntity))
            {
                throw new InvalidOperationException($"Missing validated replica entity for actor {i} on tick {tick}.");
            }

            ref readonly RaidActorState state = ref _clientStates.GetRef(localEntity);
            const float positionScale = 2 * MaxWorldCoord / RaidSimulation.WorldSize;
            float wx = state.PositionX * positionScale - MaxWorldCoord;
            float wz = state.PositionY * positionScale - MaxWorldCoord;
            sumX += wx;
            sumZ += wz;

            int clampedHealth = Math.Clamp(state.Health, 0, MaxVisualHealth);
            float height = state.Health > 0 ? 0.5f + ((float)clampedHealth / MaxVisualHealth) * 1.5f : 0.2f;
            float footprint = state.Health > 0 ? 0.75f : 0.9f;
            Matrix4x4 worldMatrix = Matrix4x4.CreateScale(footprint, height, footprint) *
                Matrix4x4.CreateTranslation(wx, height * 0.5f, wz);
            if (!_scene.UpdateTransform(_actorInstances[i], in worldMatrix))
            {
                throw new InvalidOperationException($"Missing render instance for actor {i}.");
            }

            byte band = state.Health <= 0 ? (byte)0 : state.Health < 50 ? (byte)1 : (byte)2;
            if (_actorMaterialBands[i] != band)
            {
                _actorMaterialBands[i] = band;
                if (!_scene.SetMaterial(_actorInstances[i], _healthMaterials[band]))
                {
                    throw new InvalidOperationException($"Cannot update material for actor {i}.");
                }
            }

            if (state.Health > 0 && pointLightCount < MaxPointLights)
            {
                Vector3 lightColor = band == 2 ? new Vector3(0.15f, 0.9f, 0.6f) : new Vector3(1.0f, 0.55f, 0.12f);
                _scene.PointLights[pointLightCount++] = PointLight.Create(new Vector3(wx, height + 0.6f, wz), 8.0f, lightColor, 3.0f);
            }
        }

        _scene.PointLightCount = pointLightCount;

        float invActors = 1.0f / _actors;
        Vector3 center = new(sumX * invActors, 0.75f, sumZ * invActors);
        float angle = (float)(tick * _stepSeconds * 0.6);
        _scene.Camera.Target = center;
        _scene.Camera.Position = center + new Vector3(MathF.Sin(angle) * 40.0f, 64.0f, MathF.Cos(angle) * 40.0f);
    }

    private static AssetHandle<AibouMaterial> RegisterMaterial(
        IContentManager content,
        string name,
        Vector3 tint,
        float emissiveStrength)
    {
        var material = new AibouMaterial
        {
            Name = name,
            ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
        };
        material.SetVector(MaterialParameterNames.BaseColor, new Vector4(tint, 1.0f));
        material.SetVector(MaterialParameterNames.Emissive, new Vector4(tint * emissiveStrength, 1.0f));
        material.SetScalar(MaterialParameterNames.Metallic, 0.25f);
        material.SetScalar(MaterialParameterNames.Roughness, 0.45f);
        return content.RegisterMaterial(material);
    }

    private readonly record struct RaidActorState(int Health, int PositionX, int PositionY);

    private sealed class RaidActorStateSerializer : INetComponentSerializer<RaidActorState>
    {
        public string TypeName => "GameplayRaidActorState";

        public int FieldCount => 3;

        public void Quantize(in RaidActorState source, out RaidActorState quantized) => quantized = source;

        public ulong ComputeChangeMask(in RaidActorState current, in RaidActorState baseline)
        {
            ulong mask = 0;
            if (current.Health != baseline.Health)
            {
                mask |= 1UL;
            }

            if (current.PositionX != baseline.PositionX)
            {
                mask |= 2UL;
            }

            if (current.PositionY != baseline.PositionY)
            {
                mask |= 4UL;
            }

            return mask;
        }

        public void WriteDelta(ref NetBitWriter writer, in RaidActorState current, in RaidActorState baseline, ulong changeMask)
        {
            _ = baseline;
            writer.WriteBits(changeMask, 3);
            if ((changeMask & 1UL) != 0)
            {
                writer.WriteBits(unchecked((uint)current.Health), 32);
            }

            if ((changeMask & 2UL) != 0)
            {
                writer.WriteBits(unchecked((uint)current.PositionX), 32);
            }

            if ((changeMask & 4UL) != 0)
            {
                writer.WriteBits(unchecked((uint)current.PositionY), 32);
            }
        }

        public bool TryReadDelta(ref NetBitReader reader, in RaidActorState baseline, out RaidActorState result)
        {
            if (!reader.TryReadBits(3, out ulong changeMask))
            {
                result = default;
                return false;
            }

            int health = baseline.Health;
            int positionX = baseline.PositionX;
            int positionY = baseline.PositionY;

            if ((changeMask & 1UL) != 0)
            {
                if (!reader.TryReadBits(32, out ulong rawHealth))
                {
                    result = default;
                    return false;
                }

                health = unchecked((int)(uint)rawHealth);
            }

            if ((changeMask & 2UL) != 0)
            {
                if (!reader.TryReadBits(32, out ulong rawX))
                {
                    result = default;
                    return false;
                }

                positionX = unchecked((int)(uint)rawX);
            }

            if ((changeMask & 4UL) != 0)
            {
                if (!reader.TryReadBits(32, out ulong rawY))
                {
                    result = default;
                    return false;
                }

                positionY = unchecked((int)(uint)rawY);
            }

            result = new RaidActorState(health, positionX, positionY);
            return true;
        }
    }
}
