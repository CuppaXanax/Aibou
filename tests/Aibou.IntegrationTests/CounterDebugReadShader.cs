using Aibou.Shaders;

namespace Aibou.IntegrationTests;

[AibouShader("TestCounterDebugRead", LogicalPath = "Test/CounterDebugRead")]
internal static partial class CounterDebugReadShader
{
    [ShaderBinding(0, 0)]
    private static GpuRwStructuredBuffer<uint> OutputUav;

    [ShaderBinding(0, 1)]
    private static GpuStructuredBuffer<uint> CountersSrv;

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(4, 1, 1)]
    public static void ReadCountersCS([SvDispatchThreadId] UInt3 dtid)
    {
        if (dtid.x < 4u)
        {
            OutputUav[dtid.x] = CountersSrv[dtid.x];
        }
    }
}
