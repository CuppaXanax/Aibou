using System.Runtime.InteropServices;

namespace Aibou.RHI;

/// <summary>Describes one vertex input attribute, including its shader semantic, data format, and byte offset within a vertex.</summary>
public readonly record struct RHIVertexElement(string SemanticName, uint SemanticIndex, RHIVertexFormat Format, uint OffsetBytes, int Location = -1);
