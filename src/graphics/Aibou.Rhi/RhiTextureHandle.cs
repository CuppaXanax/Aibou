using System.Runtime.InteropServices;

namespace Aibou.Rhi;

public readonly record struct RhiTextureHandle(uint Value) { public bool IsValid => Value != 0; public static RhiTextureHandle Invalid => default; }
