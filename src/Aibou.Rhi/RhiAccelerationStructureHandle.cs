using System.Runtime.InteropServices;

namespace Aibou.Rhi;

public readonly record struct RhiAccelerationStructureHandle(uint Value) { public bool IsValid => Value != 0; public static RhiAccelerationStructureHandle Invalid => default; }
