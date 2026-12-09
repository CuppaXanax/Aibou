using System.Runtime.InteropServices;

namespace Aibou.Rhi;

[StructLayout(LayoutKind.Sequential)]
public readonly record struct RhiViewport(float X, float Y, float Width, float Height, float MinDepth = 0f, float MaxDepth = 1f);
