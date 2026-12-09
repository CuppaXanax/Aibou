using System.Runtime.InteropServices;

namespace Aibou.Rhi;

[StructLayout(LayoutKind.Sequential)]
public readonly record struct RhiScissorRect(int Left, int Top, int Right, int Bottom);
