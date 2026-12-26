using Aibou.Shaders;

namespace Aibou.Vfx;

/// <summary>Single-cell grid update evaluated against the read-only source buffer.</summary>
public delegate Float4 VfxGridUpdate(Int3 cell, VfxGridFrame frame);
