using System.Runtime.InteropServices;

namespace Aibou.Rhi;

public sealed record RhiComputePipelineDesc
{
    public required ReadOnlyMemory<byte> ComputeShaderBytecode { get; init; }
    public uint RootConstant32BitCount { get; init; } = 32;
    public string? DebugName { get; init; }
}
