using System.Runtime.InteropServices;

namespace Aibou.Rhi;

/// <summary>Describes one vertex input attribute, including its shader semantic, data format, and byte offset within a vertex.</summary>
public readonly record struct RhiVertexElement(string SemanticName, uint SemanticIndex, RhiVertexFormat Format, uint OffsetBytes, int Location = -1);
