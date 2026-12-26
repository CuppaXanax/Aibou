using System.Runtime.InteropServices;
using Aibou.Shaders;

namespace Aibou.Vfx.Shaders;

/// <summary>Captures current source particle alive/position snapshots on the GPU before simulation.</summary>
[AibouShader("AibouVfxEventCapture", LogicalPath = "Vfx/EventCapture")]
internal static partial class VfxEventCaptureShader
{
    [StructLayout(LayoutKind.Sequential, Size = 16)]
    internal struct Constants
    {
        public uint ParticleCount;
        public uint StateOffset;
        public uint Pad0;
        public uint Pad1;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static Constants Params;

    [ShaderBinding(0, 1)]
    private static GpuRwStructuredBuffer<GpuParticleEventSnapshot> PrevStateUav;

    [ShaderBinding(0, 2)]
    private static GpuStructuredBuffer<VfxPoint> Particles;

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(64, 1, 1)]
    public static void EventCaptureCS([SvDispatchThreadId] UInt3 dtid)
    {
        uint idx = dtid.x;
        if (idx >= Params.ParticleCount)
        {
            return;
        }

        VfxPoint p = Particles[idx];
        GpuParticleEventSnapshot snapshot;
        snapshot.Position = p.Position;
        snapshot.Alive = p.Alive != 0u ? 1u : 0u;
        PrevStateUav[Params.StateOffset + idx] = snapshot;
    }
}
