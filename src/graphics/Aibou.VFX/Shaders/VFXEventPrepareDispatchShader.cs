using System.Runtime.InteropServices;
using Aibou.Shaders;

namespace Aibou.VFX.Shaders;

/// <summary>Writes GPU DispatchIndirect group counts from the bounded event count without CPU readback.</summary>
[AibouShader("AibouVFXEventPrepareDispatch", LogicalPath = "VFX/EventPrepareDispatch")]
internal static partial class VFXEventPrepareDispatchShader
{
    [StructLayout(LayoutKind.Sequential, Size = 16)]
    internal struct Constants
    {
        public uint MaxEvents;
        public uint Pad0;
        public uint Pad1;
        public uint Pad2;
    }

    [ConstantBuffer]
    [ShaderBinding(0, 0)]
    private static Constants Params;

    [ShaderBinding(0, 1)]
    private static GpuRwStructuredBuffer<uint> IndirectArgsUav;

    [ShaderBinding(0, 2)]
    private static GpuStructuredBuffer<uint> Counters;

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(1, 1, 1)]
    public static void EventPrepareDispatchCS([SvDispatchThreadId] UInt3 dtid)
    {
        if (dtid.x != 0u)
        {
            return;
        }

        uint eventCount = Counters[0];
        if (eventCount > Params.MaxEvents)
        {
            eventCount = Params.MaxEvents;
        }

        uint groupsX = (eventCount + 63u) / 64u;
        IndirectArgsUav[0] = groupsX;
        IndirectArgsUav[1] = 1u;
        IndirectArgsUav[2] = 1u;
        IndirectArgsUav[3] = 0u;
    }
}
