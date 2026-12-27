using System.Runtime.InteropServices;
using Aibou.Shaders;

namespace Aibou.VFX.Shaders;

/// <summary>
/// Detects birth, death, and floor-collision transitions on a source particle pool, appends bounded
/// event records, tracks overflow counters, and advances the per-slot snapshot on the GPU.
/// </summary>
[AibouShader("AibouVFXEventGenerate", LogicalPath = "VFX/EventGenerate")]
internal static partial class VFXEventGenerateShader
{
    [StructLayout(LayoutKind.Sequential, Size = 32)]
    internal struct Constants
    {
        public uint ParticleCount;
        public uint StateOffset;
        public uint RouteStart;
        public uint RouteCount;

        public uint MaxEvents;
        public uint EnableFloorCollision;
        public float FloorY;
        public float FloorEpsilon;
    }

    [ShaderBinding(0, 0)]
    private static GpuRwStructuredBuffer<GpuParticleEventRecord> EventsUav;

    [ShaderBinding(0, 1)]
    private static GpuRwStructuredBuffer<uint> CountersUav;

    [ShaderBinding(0, 2)]
    private static GpuStructuredBuffer<VFXPoint> Particles;

    [ShaderBinding(0, 3)]
    private static GpuStructuredBuffer<GpuEventRouteDesc> Routes;

    [ShaderBinding(0, 4)]
    private static GpuStructuredBuffer<GpuParticleEventSnapshot> PrevState;

    [ShaderBinding(0, 5)]
    private static GpuStructuredBuffer<Constants> SourceParams;

    private static void EmitForKind(Constants cfg, uint kind, Float3 position, Float3 velocity)
    {
        uint start = cfg.RouteStart;
        uint end = start + cfg.RouteCount;
        for (uint r = start; r < end; r = r + 1u)
        {
            GpuEventRouteDesc route = Routes[r];
            if (route.EventKind != kind)
            {
                continue;
            }

            GpuInterlocked.Add(ref CountersUav[8], 1u, out uint eventIndex);
            if (eventIndex < cfg.MaxEvents)
            {
                GpuParticleEventRecord record;
                record.Position = position;
                record.Kind = kind;
                record.Velocity = velocity;
                record.RouteIndex = r;
                EventsUav[eventIndex] = record;

                GpuInterlocked.Add(ref CountersUav[0], 1u);
                GpuInterlocked.Add(ref CountersUav[4], 1u);
            }
            else
            {
                GpuInterlocked.Add(ref CountersUav[1], 1u);
                GpuInterlocked.Add(ref CountersUav[5], 1u);
            }
        }
    }

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(64, 1, 1)]
    public static void EventGenerateCS([SvDispatchThreadId] UInt3 dtid)
    {
        Constants cfg = SourceParams[0];
        uint idx = dtid.x;
        if (idx >= cfg.ParticleCount)
        {
            return;
        }

        uint stateIdx = cfg.StateOffset + idx;
        GpuParticleEventSnapshot prev = PrevState[stateIdx];
        VFXPoint p = Particles[idx];

        uint wasAlive = prev.Alive != 0u ? 1u : 0u;
        uint isAlive = p.Alive != 0u ? 1u : 0u;

        // Spawn (birth): 0 -> 1
        if (wasAlive == 0u && isAlive != 0u)
        {
            EmitForKind(cfg, 0u, p.Position, p.Velocity);
        }

        // Death: 1 -> 0
        if (wasAlive != 0u && isAlive == 0u)
        {
            EmitForKind(cfg, 1u, p.Position, p.Velocity);
        }

        // Floor collision while alive
        if (cfg.EnableFloorCollision != 0u && isAlive != 0u)
        {
            float floorThreshold = cfg.FloorY + cfg.FloorEpsilon;
            bool crossedFloor = wasAlive != 0u && prev.Position.y > floorThreshold && p.Position.y <= floorThreshold;
            bool penetratingFloor = p.Position.y < cfg.FloorY && p.Velocity.y < 0.0f;
            if (crossedFloor || penetratingFloor)
            {
                Float3 hitPos = new Float3(p.Position.x, cfg.FloorY, p.Position.z);
                EmitForKind(cfg, 2u, hitPos, p.Velocity);
            }
        }
    }
}
