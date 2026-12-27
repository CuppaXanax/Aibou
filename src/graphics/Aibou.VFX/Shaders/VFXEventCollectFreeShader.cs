using System.Runtime.InteropServices;
using Aibou.Shaders;

namespace Aibou.VFX.Shaders;

/// <summary>Collects inactive slot indices from a target child pool into a GPU free-list.</summary>
[AibouShader("AibouVFXEventCollectFree", LogicalPath = "VFX/EventCollectFree")]
internal static partial class VFXEventCollectFreeShader
{
    [StructLayout(LayoutKind.Sequential, Size = 16)]
    internal struct Constants
    {
        public uint ParticleCount;
        public uint FreeListOffset;
        public uint TargetPoolIndex;
        public uint Pad0;
    }

    [ShaderBinding(0, 0)]
    private static GpuRwStructuredBuffer<uint> FreeListUav;

    [ShaderBinding(0, 1)]
    private static GpuRwStructuredBuffer<uint> CountersUav;

    [ShaderBinding(0, 2)]
    private static GpuStructuredBuffer<VFXPoint> Particles;

    [ShaderBinding(0, 3)]
    private static GpuStructuredBuffer<Constants> TargetParams;

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(64, 1, 1)]
    public static void EventCollectFreeCS([SvDispatchThreadId] UInt3 dtid)
    {
        Constants cfg = TargetParams[0];
        uint idx = dtid.x;
        if (idx >= cfg.ParticleCount)
        {
            return;
        }

        VFXPoint p = Particles[idx];
        if (p.Alive == 0u)
        {
            uint freeCountIndex = 12u + cfg.TargetPoolIndex * 2u;
            GpuInterlocked.Add(ref CountersUav[freeCountIndex], 1u, out uint freeIndex);
            if (freeIndex < cfg.ParticleCount)
            {
                FreeListUav[cfg.FreeListOffset + freeIndex] = idx;
            }
        }
    }
}
