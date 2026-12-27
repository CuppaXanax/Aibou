using System.Runtime.InteropServices;

namespace Aibou.RHI;

/// <summary>Defines the pixel-space rectangle that clips rasterized fragments.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct RHIScissorRect(int Left, int Top, int Right, int Bottom);
