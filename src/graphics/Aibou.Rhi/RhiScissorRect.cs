using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Defines the pixel-space rectangle that clips rasterized fragments.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct RhiScissorRect(int Left, int Top, int Right, int Bottom);
