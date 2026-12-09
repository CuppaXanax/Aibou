using System.Runtime.InteropServices;

namespace Aibou.Rhi;

public readonly record struct RhiSamplerHandle(uint Value) { public bool IsValid => Value != 0; public static RhiSamplerHandle Invalid => default; }
