using System.Runtime.InteropServices;

namespace Aibou.Rhi;

public readonly record struct RhiPipelineHandle(uint Value) { public bool IsValid => Value != 0; public static RhiPipelineHandle Invalid => default; }
