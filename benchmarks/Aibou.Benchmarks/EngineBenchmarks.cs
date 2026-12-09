using System.Numerics;
using Aibou.Core.Memory;
using Aibou.World;
using BenchmarkDotNet.Attributes;

namespace Aibou.Benchmarks;

[MemoryDiagnoser]
public class EngineBenchmarks
{
    private LinearArena _arena = null!;
    private UnmanagedPool<Matrix4x4> _pool = null!;
    private Aibou.World.World _world = null!;

    [Params(10_000, 50_000, 100_000)]
    public int EntityCount;

    private struct Velocity
    {
        public Vector3 Linear;
    }

    [GlobalSetup]
    public void Setup()
    {
        _arena = new LinearArena(1024 * 1024);
        _pool = new UnmanagedPool<Matrix4x4>(4096);
        _world = new Aibou.World.World(maxEntities: 131072);

        var velTable = _world.Table<Velocity>();
        for (int i = 0; i < EntityCount; i++)
        {
            var e = _world.Spawn();
            velTable.Set(e.Id, new Velocity { Linear = new Vector3(1.0f, 0.5f, -0.25f) });
        }
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _arena.Dispose();
        _pool.Dispose();
        _world.Dispose();
    }

    [Benchmark]
    public int LinearArena_Allocate1024Matrices()
    {
        _arena.Reset();
        var span = _arena.Allocate<Matrix4x4>(1024);
        return span.Length;
    }

    [Benchmark]
    public int UnmanagedPool_AllocateAndFree1024()
    {
        int count = 0;
        for (int i = 0; i < 1024; i++)
        {
            var h = _pool.Allocate(Matrix4x4.Identity);
            if (_pool.Free(h)) count++;
        }
        return count;
    }

    [Benchmark]
    public void World_100kEntities_VelocityAndTransformPropagation()
    {
        var velTable = _world.Table<Velocity>();
        var velocities = velTable.Values;
        var entities = velTable.Entities;
        var transforms = _world.Transforms;
        const float dt = 1.0f / 60.0f;

        for (int i = 0; i < velocities.Length; i++)
        {
            ref var node = ref transforms.GetNodeBySlotRef(entities[i].SlotIndex);
            node.Local.Position += velocities[i].Linear * dt;
            node.Dirty = true;
        }

        transforms.PropagateWorldMatrices();
    }
}
