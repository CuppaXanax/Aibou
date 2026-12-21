namespace Aibou.Drawing;

/// <summary>Provides stable OpenType font bytes and a face index for an optional shaping engine.</summary>
/// <remarks>The returned bytes must remain unchanged for the lifetime of the face.</remarks>
public interface IDrawingOpenTypeFontFace : IDrawingFontFace
{
    /// <summary>Gets the complete OpenType font or collection data.</summary>
    ReadOnlyMemory<byte> OpenTypeData { get; }
    /// <summary>Gets the zero-based face index within a font collection.</summary>
    int FaceIndex { get; }
}
