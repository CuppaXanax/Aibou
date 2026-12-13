using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Represents RHI scissor rect.</summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct RhiScissorRect(int Left, int Top, int Right, int Bottom);
