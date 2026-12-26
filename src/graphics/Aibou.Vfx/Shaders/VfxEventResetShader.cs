using System.Runtime.InteropServices;
using Aibou.Shaders;

namespace Aibou.Vfx.Shaders;

/// <summary>Resets per-step GPU event counters, allocation cursors, and target free-list counters.</summary>
[AibouShader("AibouVfxEventReset", LogicalPath = "Vfx/EventReset")]
internal static partial class VfxEventResetShader
{
    [StructLayout(LayoutKind.Sequential, Size = 16)]
    internal struct Constants
    {
        public uint ResetCumulative;
        public uint TargetPoolCount;
        public uint Seed;
        public uint TimeBits;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static Constants Params;

    [ShaderBinding(0, 1)]
    private static GpuRwStructuredBuffer<uint> CountersUav;

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(1, 1, 1)]
    public static void EventResetCS([SvDispatchThreadId] UInt3 dtid)
    {
        if (dtid.x != 0u)
        {
            return;
        }

        // Debug ABI words: [eventCount, droppedEvents, spawnedCount, droppedSpawns].
        CountersUav[0] = 0u;
        CountersUav[1] = 0u;
        CountersUav[2] = 0u;
        CountersUav[3] = 0u;

        if (Params.ResetCumulative != 0u)
        {
            CountersUav[4] = 0u;
            CountersUav[5] = 0u;
            CountersUav[6] = 0u;
            CountersUav[7] = 0u;
        }

        // Internal atomic cursors and frame state: [8] eventCursor, [9] spawnBudgetCursor, [10] seed, [11] timeBits.
        CountersUav[8] = 0u;
        CountersUav[9] = 0u;
        CountersUav[10] = Params.Seed;
        CountersUav[11] = Params.TimeBits;

        uint poolCount = Params.TargetPoolCount;
        for (uint i = 0u; i < poolCount; i = i + 1u)
        {
            CountersUav[12u + i * 2u] = 0u;
            CountersUav[13u + i * 2u] = 0u;
        }
    }
}
