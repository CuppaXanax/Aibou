using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Represents RHI vertex element.</summary>
public readonly record struct RhiVertexElement(string SemanticName, uint SemanticIndex, RhiVertexFormat Format, uint OffsetBytes, int Location = -1);
