using System.Runtime.InteropServices;

namespace Aibou.Rhi;

public readonly record struct RhiBufferDesc(
    ulong SizeBytes,
    RhiBufferUsage Usage,
    RhiHeapType HeapType = RhiHeapType.Default,
    uint StructureStrideBytes = 0,
    string? DebugName = null);
