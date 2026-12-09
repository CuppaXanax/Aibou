using System.Runtime.InteropServices;

namespace Aibou.Rhi;

public readonly record struct RhiBufferHandle(uint Value) { public bool IsValid => Value != 0; public static RhiBufferHandle Invalid => default; }
