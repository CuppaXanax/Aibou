using Aibou.Shaders;

namespace Aibou.VFX;

/// <summary>Single-cell grid update evaluated against the read-only source buffer.</summary>
public delegate Float4 VFXGridUpdate(Int3 cell, VFXGridFrame frame);
