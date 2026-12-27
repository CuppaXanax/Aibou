using System.Runtime.InteropServices;

namespace Aibou.RHI;

/// <summary>Defines the pixel-space viewport rectangle and normalized depth range used for rasterization.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct RHIViewport(float X, float Y, float Width, float Height, float MinDepth = 0f, float MaxDepth = 1f);
