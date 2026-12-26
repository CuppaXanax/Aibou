using System.Runtime.InteropServices;
using Aibou.Shaders;
using static Aibou.Shaders.ShaderMath;

namespace Aibou.Vfx.Shaders;

/// <summary>
/// Indirectly dispatched GPU child-spawning stage consuming bounded events and allocating free slots
/// without CPU readback.
/// </summary>
[AibouShader("AibouVfxEventSpawn", LogicalPath = "Vfx/EventSpawn")]
internal static partial class VfxEventSpawnShader
{
    [StructLayout(LayoutKind.Sequential, Size = 32)]
    internal struct Constants
    {
        public uint TargetPoolIndex;
        public uint FreeListOffset;
        public uint TargetPoolCapacity;
        public uint MaxEvents;

        public uint MaxSpawns;
        public uint Seed;
        public float Time;
        public uint Pad0;
    }

    [ShaderBinding(0, 0)]
    private static GpuRwStructuredBuffer<VfxPoint> TargetParticlesUav;

    [ShaderBinding(0, 1)]
    private static GpuRwStructuredBuffer<uint> CountersUav;

    [ShaderBinding(0, 2)]
    private static GpuStructuredBuffer<GpuParticleEventRecord> Events;

    [ShaderBinding(0, 3)]
    private static GpuStructuredBuffer<GpuEventRouteDesc> Routes;

    [ShaderBinding(0, 4)]
    private static GpuStructuredBuffer<uint> FreeList;

    [ShaderBinding(0, 5)]
    private static GpuStructuredBuffer<Constants> TargetParams;

    private static uint Hash(uint state)
    {
        uint x = state ^ 2747636419u;
        x = x * 2654435769u;
        x = x ^ (x >> 16);
        x = x * 2654435769u;
        x = x ^ (x >> 16);
        x = x * 2654435769u;
        return x;
    }

    private static float HashToUnitFloat(uint state)
    {
        return (float)(Hash(state) & 16777215u) * (1.0f / 16777216.0f);
    }

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(64, 1, 1)]
    public static void EventSpawnCS([SvDispatchThreadId] UInt3 dtid)
    {
        Constants cfg = TargetParams[0];
        uint evIdx = dtid.x;
        uint eventCount = CountersUav[0];
        if (evIdx >= eventCount || evIdx >= cfg.MaxEvents)
        {
            return;
        }

        GpuParticleEventRecord ev = Events[evIdx];
        GpuEventRouteDesc route = Routes[ev.RouteIndex];
        if (route.TargetPoolIndex != cfg.TargetPoolIndex)
        {
            return;
        }

        uint frameSeed = CountersUav[10];
        uint freeCountSlot = 12u + cfg.TargetPoolIndex * 2u;
        uint freeCursorSlot = 13u + cfg.TargetPoolIndex * 2u;
        uint availableFree = CountersUav[freeCountSlot];

        // Reserve the burst once. Rejected requests never enter the particle loop.
        GpuInterlocked.Add(ref CountersUav[9], route.SpawnCount, out uint spawnTicket);
        uint granted = Min(route.SpawnCount, cfg.MaxSpawns - Min(spawnTicket, cfg.MaxSpawns));
        GpuInterlocked.Add(ref CountersUav[freeCursorSlot], granted, out uint firstFree);
        uint capacity = Min(availableFree, cfg.TargetPoolCapacity);
        uint accepted = Min(granted, capacity - Min(firstFree, capacity));
        uint dropped = route.SpawnCount - accepted;
        GpuInterlocked.Add(ref CountersUav[3], dropped);
        GpuInterlocked.Add(ref CountersUav[7], dropped);
        GpuInterlocked.Add(ref CountersUav[2], accepted);
        GpuInterlocked.Add(ref CountersUav[6], accepted);

        for (uint i = 0u; i < accepted; i = i + 1u)
        {
            uint slot = FreeList[cfg.FreeListOffset + firstFree + i];
            uint baseSeed = Hash(frameSeed ^ (evIdx * 747796405u) ^ (i * 2891336453u) ^ (slot * 277803737u));

            float rSpeed = HashToUnitFloat(baseSeed + 1u);
            float rLife = HashToUnitFloat(baseSeed + 2u);
            float rSize = HashToUnitFloat(baseSeed + 3u);
            float rRot = HashToUnitFloat(baseSeed + 4u);
            float rAng = HashToUnitFloat(baseSeed + 5u);
            float rAzimuth = HashToUnitFloat(baseSeed + 6u);
            float rZ = HashToUnitFloat(baseSeed + 7u);

            float z = rZ * 2.0f - 1.0f;
            float rXy = Sqrt(Max(0.0f, 1.0f - z * z));
            float phi = rAzimuth * 6.2831853f;
            Float3 dir = new Float3(rXy * Cos(phi), rXy * Sin(phi), z);

            float speed = Lerp(route.SpeedMin, route.SpeedMax, rSpeed);

            VfxPoint child;
            child.Position = ev.Position;
            child.Age = 0.0f;
            child.Velocity = ev.Velocity * route.InheritVelocity + dir * speed;
            child.Lifetime = Max(0.001f, Lerp(route.LifetimeMin, route.LifetimeMax, rLife));
            child.Color = route.Color;
            child.Size = Lerp(route.SizeMin, route.SizeMax, rSize);
            child.Rotation = rRot * 6.2831853f;
            child.AngularVelocity = Lerp(route.AngularVelocityMin, route.AngularVelocityMax, rAng);
            child.Alive = 1u;

            TargetParticlesUav[slot] = child;
        }
    }
}
