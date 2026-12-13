using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Describes an RHI GPU buffer resource.</summary>
/// <param name="SizeBytes">The size of the buffer in bytes.</param>
/// <param name="Usage">The allowed buffer usage flags.</param>
/// <param name="HeapType">The memory heap placement.</param>
/// <param name="StructureStrideBytes">The element stride in bytes for structured buffers.</param>
/// <param name="DebugName">An optional debug label for graphics diagnostics.</param>
public readonly record struct RhiBufferDesc(
    ulong SizeBytes,
    RhiBufferUsage Usage,
    RhiHeapType HeapType = RhiHeapType.Default,
    uint StructureStrideBytes = 0,
    string? DebugName = null);
