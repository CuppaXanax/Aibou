using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Math;

namespace Aibou.Rendering.Ui;

/// <summary>
/// Represents a single 2D UI quad vertex in physical back-buffer pixel coordinates with texture coordinates and RGBA color.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct UiVertex
{
    /// <summary>
    /// Vertex position in physical back-buffer pixels (origin at top-left).
    /// </summary>
    public Vector2 Position;

    /// <summary>
    /// Normalized texture coordinates in <c>[0, 1]</c>.
    /// </summary>
    public Vector2 TexCoord;

    /// <summary>
    /// Linear RGBA vertex tint color.
    /// </summary>
    public Color4 Color;

    /// <summary>
    /// Initializes a new <see cref="UiVertex"/>.
    /// </summary>
    public UiVertex(Vector2 position, Vector2 texCoord, Color4 color)
    {
        Position = position;
        TexCoord = texCoord;
        Color = color;
    }
}
