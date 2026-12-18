using System.Numerics;
using Aibou.Networking;
using Aibou.World;
using Aibou.World.Networking;

namespace Aibou.Benchmarks;

/// <summary>Server-side destructibles. The permanent plot index is not an ECS or network slot.</summary>
internal sealed class MmoIsland
{
    internal const int PropCount = 49_000;
    private const int DistrictPlots = 96, HotPlots = 10 * DistrictPlots;
    private const int LocalHits = 48, Hits = LocalHits + 16;
    private const int Sleeping = int.MaxValue;
    private readonly EntityId[] _plots = new EntityId[PropCount];
    private readonly int[] _woken = new int[Hits];
    private readonly EntityWorld _world;
    private readonly ReplicationManager _replication;
    private readonly SpatialInterestGrid _grid;
    private readonly MmoArenaLayout _layout;
    private readonly ComponentTable<Prop> _props;
    private readonly ComponentTable<NetTransform3D> _poses;
    private int _hot, _remote;
    internal long Wakeups { get; private set; }
    internal long Rebuilds { get; private set; }
    internal int Count => _props.Count;
    internal int Movers => _grid.Count - _props.Count;

    internal MmoIsland(MmoArenaLayout layout, EntityWorld world, ReplicationManager replication, SpatialInterestGrid grid)
    {
        _layout = layout;
        _world = world;
        _replication = replication;
        _grid = grid;
        _props = world.Table<Prop>();
        _poses = world.Table<NetTransform3D>();
        for (int i = 0; i < PropCount; i++)
        {
            Build(i, 1 + i % 8);
        }
    }

    private void Build(int plot, int health)
    {
        float angle = plot * 2.399963f;
        float radius;
        Vector3 center = default;
        if (plot < HotPlots)
        {
            int district = plot / DistrictPlots;
            center = _layout.Center(district == 0 ? 0 : _layout.LocalCapacity + (district - 1) * 8);
            radius = 10 + 22 * MathF.Sqrt((plot % DistrictPlots + .5f) / DistrictPlots);
        }
        else
        {
            // Leave an open plaza around the local spawn.
            radius = MathF.Sqrt(100 + (760 * 760 - 100) * ((plot - HotPlots + .5f) / (PropCount - HotPlots)));
        }

        Vector3 position = center + radius * new Vector3(MathF.Sin(angle), 0, MathF.Cos(angle));
        var id = _plots[plot] = _world.Spawn().Id;
        _poses.Set(id, new NetTransform3D(position, Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle)));
        _props.Set(id, new Prop((byte)(((plot / 3 % 4) << 4) | health)));
        var net = _replication.Replicate(id);
        _grid.UpdatePosition(net.Index, position.X, position.Z);
        // A new slot is always polled once, even with a long interval.
        _replication.SetPollFrequency(net, Sleeping);
    }

    internal void Damage()
    {
        float dt = (float)_layout.Dt;
        _world.BeginFrame(dt);
        for (int i = 0; i < Hits; i++)
        {
            // Concentrate impacts around the ten fights, but also churn distant plots.
            int plot = i < LocalHits ? _hot : HotPlots + _remote;
            if (i < LocalHits)
            {
                _hot = (_hot + 37) % HotPlots;
            }
            else
            {
                _remote = (_remote + 97) % (PropCount - HotPlots);
            }

            var id = _plots[plot];
            _replication.SetPollFrequency(id, 1);
            _woken[i] = plot;
            Wakeups++;
            ref var prop = ref _props.GetRef(id);
            prop = new Prop((byte)(prop.Packed - 1));
            if (prop.Health == 0)
            {
                _replication.StopReplicating(id);
                _world.Despawn(id);
                _plots[plot] = EntityId.Invalid;
            }
        }

        _world.EndFrame(dt);
        foreach (int plot in _woken)
        {
            if (!_plots[plot].IsValid)
            {
                Build(plot, 8);
                Rebuilds++;
            }
        }
    }

    internal void SleepAfterFlush()
    {
        foreach (int plot in _woken)
        {
            _replication.SetPollFrequency(_plots[plot], Sleeping);
        }
    }

    // Used only after timing: distinguish live, spatially indexed sleepers from
    // pending-destroy network slots that are still awaiting acknowledgements.
    internal int CountSleeping()
    {
        int count = 0;
        foreach (var id in _props.Entities)
        {
            if (_replication.EntityMap.TryGetNetId(id, out var net) && _replication.GetPollFrequency(net) == Sleeping &&
                _grid.TryGetPosition(net.Index, out _, out _))
            {
                count++;
            }
        }
        return count;
    }

    internal readonly record struct Prop(byte Packed)
    {
        internal int Health => Packed & 15;
        internal int Kind => Packed >> 4;
    }

    internal sealed class PropSerializer : INetComponentSerializer<Prop>
    {
        public string TypeName => "Aibou.Benchmarks.IslandProp";
        public int FieldCount => 1;
        public void Quantize(in Prop source, out Prop quantized) => quantized = source;
        public ulong ComputeChangeMask(in Prop current, in Prop baseline) => current == baseline ? 0UL : 1UL;
        public void WriteDelta(ref NetBitWriter writer, in Prop current, in Prop baseline, ulong changeMask)
        {
            writer.WriteBool(changeMask != 0);
            if (changeMask != 0)
            {
                writer.WriteByte(current.Packed);
            }
        }

        public bool TryReadDelta(ref NetBitReader reader, in Prop baseline, out Prop result)
        {
            result = reader.ReadBool() ? new Prop(reader.ReadByte()) : baseline;
            return !reader.HasError;
        }
    }
}
