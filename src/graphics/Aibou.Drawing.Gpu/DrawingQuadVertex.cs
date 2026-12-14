using System.Runtime.InteropServices;
using Aibou.Shaders;

namespace Aibou.Drawing.Gpu;

/// <summary>Vertex data for a 2D drawing triangle.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct DrawingQuadVertex
{
    /// <summary>Position in target pixel coordinates.</summary>
    [VertexInput("POSITION")]
    public Float2 Position;

    /// <summary>Local coordinates used for paint evaluation.</summary>
    [VertexInput("TEXCOORD")]
    public Float2 LocalPosition;

    /// <summary>Premultiplied RGBA color.</summary>
    [VertexInput("COLOR")]
    public Float4 Color;

    /// <summary>Creates a drawing vertex.</summary>
    public DrawingQuadVertex(Float2 position, Float2 localPosition, Float4 color)
    {
        Position = position;
        LocalPosition = localPosition;
        Color = color;
    }
}
