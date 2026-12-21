using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Aibou.Drawing;

/// <summary>Resolves glyphs across an ordered primary-and-fallback face list.</summary>
public sealed class DrawingFontFallbackChain : IDrawingFontFace, IDrawingKerningFontFace, IDrawingVariableFontFace
{
    private readonly IDrawingFontFace[] _faces;

    /// <summary>Creates a chain with at least one font face.</summary>
    public DrawingFontFallbackChain(params IDrawingFontFace[] faces)
    {
        ArgumentNullException.ThrowIfNull(faces);
        List<IDrawingFontFace> flattened = [];
        foreach (IDrawingFontFace face in faces)
        {
            ArgumentNullException.ThrowIfNull(face);
            if (face is DrawingFontFallbackChain chain)
            {
                flattened.AddRange(chain._faces);
            }
            else
            {
                flattened.Add(face);
            }

            if (flattened.Count > 255)
            {
                throw new ArgumentOutOfRangeException(nameof(faces));
            }
        }
        if (flattened.Count == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(faces));
        }

        _faces = flattened.ToArray();
    }

    /// <summary>Gets the number of faces in the chain.</summary>
    public int FaceCount => _faces.Length;
    /// <summary>Gets the face at the specified primary-to-fallback index.</summary>
    public IDrawingFontFace GetFace(int index) => _faces[index];
    /// <inheritdoc />
    public string FamilyName => _faces[0].FamilyName;
    /// <inheritdoc />
    public float UnitsPerEm => _faces[0].UnitsPerEm;
    /// <inheritdoc />
    public float Ascent => _faces.Max(face => face.Ascent / face.UnitsPerEm * UnitsPerEm);
    /// <inheritdoc />
    public float Descent => _faces.Min(face => face.Descent / face.UnitsPerEm * UnitsPerEm);
    /// <inheritdoc />
    public float LineGap => _faces.Max(face => face.LineGap / face.UnitsPerEm * UnitsPerEm);

    /// <inheritdoc />
    public bool TryGetGlyphId(int codePoint, out uint glyphId)
    {
        for (int i = 0; i < _faces.Length; i++)
        {
            if (!_faces[i].TryGetGlyphId(codePoint, out uint childId) || childId == 0)
            {
                continue;
            }

            glyphId = ((uint)(i + 1) << 24) | (childId & 0x00ffffff);
            return true;
        }
        glyphId = 0;
        return false;
    }

    /// <inheritdoc />
    public DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize)
    {
        return TryResolveGlyph(glyphId, out IDrawingFontFace? face, out uint childGlyphId)
            ? face.GetGlyphMetrics(childGlyphId, fontSize)
            : default;
    }

    /// <inheritdoc />
    public DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize, DrawingFontVariations variations)
    {
        ArgumentNullException.ThrowIfNull(variations);
        if (!TryResolveGlyph(glyphId, out IDrawingFontFace? face, out uint childGlyphId))
        {
            return default;
        }

        return face is IDrawingVariableFontFace variable
            ? variable.GetGlyphMetrics(childGlyphId, fontSize, variations)
            : face.GetGlyphMetrics(childGlyphId, fontSize);
    }

    /// <inheritdoc />
    public bool TryGetGlyphOutline(uint glyphId, float fontSize, DrawingPathBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return TryResolveGlyph(glyphId, out IDrawingFontFace? face, out uint childGlyphId) &&
            face.TryGetGlyphOutline(childGlyphId, fontSize, builder);
    }

    /// <inheritdoc />
    public bool TryGetGlyphOutline(
        uint glyphId,
        float fontSize,
        DrawingFontVariations variations,
        DrawingPathBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(variations);
        ArgumentNullException.ThrowIfNull(builder);
        if (!TryResolveGlyph(glyphId, out IDrawingFontFace? face, out uint childGlyphId))
        {
            return false;
        }

        return face is IDrawingVariableFontFace variable
            ? variable.TryGetGlyphOutline(childGlyphId, fontSize, variations, builder)
            : face.TryGetGlyphOutline(childGlyphId, fontSize, builder);
    }

    /// <inheritdoc />
    public float GetKerning(uint leftGlyphId, uint rightGlyphId, float fontSize)
    {
        int leftFace = FaceIndex(leftGlyphId);
        if (leftFace < 0 || leftFace != FaceIndex(rightGlyphId) || _faces[leftFace] is not IDrawingKerningFontFace kerning)
        {
            return 0;
        }

        return kerning.GetKerning(leftGlyphId & 0x00ffffff, rightGlyphId & 0x00ffffff, fontSize);
    }

    private int FaceIndex(uint glyphId)
    {
        int index = (int)(glyphId >> 24) - 1;
        return (uint)index < (uint)_faces.Length ? index : -1;
    }

    /// <summary>Resolves a chain glyph to the underlying face and its local glyph ID for face-specific rendering.</summary>
    public bool TryResolveGlyph(uint glyphId, [NotNullWhen(true)] out IDrawingFontFace? face, out uint childGlyphId)
    {
        int index = FaceIndex(glyphId);
        if (index < 0)
        {
            face = null;
            childGlyphId = 0;
            return false;
        }

        face = _faces[index];
        childGlyphId = glyphId & 0x00ffffff;
        return true;
    }
}
