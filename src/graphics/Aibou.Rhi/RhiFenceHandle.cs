using System.Runtime.InteropServices;

namespace Aibou.Rhi;

public readonly record struct RhiFenceHandle(uint Value) { public bool IsValid => Value != 0; public static RhiFenceHandle Invalid => default; }
