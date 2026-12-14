using System.Numerics;

namespace Aibou.Drawing;

/// <summary>A compact scalable vector face covering printable ASCII characters.</summary>
public sealed class VectorBuiltinFontFace : IDrawingFontFace
{
    /// <inheritdoc />
    public string FamilyName => "Aibou Vector";
    /// <inheritdoc />
    public float UnitsPerEm => 1000;
    /// <inheritdoc />
    public float Ascent => 800;
    /// <inheritdoc />
    public float Descent => -200;
    /// <inheritdoc />
    public float LineGap => 200;

    /// <inheritdoc />
    public bool TryGetGlyphId(int codePoint, out uint glyphId)
    {
        glyphId = (uint)codePoint;
        return codePoint is >= 32 and <= 126;
    }

    /// <inheritdoc />
    public DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize)
    {
        if (glyphId is < 32 or > 126) return default;
        float scale = fontSize / UnitsPerEm;
        if (glyphId == 32)
            return new DrawingGlyphMetrics(360 * scale, Vector2.Zero, default);
        float width = glyphId is 'I' or '!' or '|' or '.' or ',' or ':' or ';' ? 350 : 650;
        DrawingRect bounds = new(50 * scale, -760 * scale, (width - 100) * scale, 680 * scale);
        return new DrawingGlyphMetrics(width * scale, new Vector2(bounds.X, bounds.Y), bounds);
    }

    /// <inheritdoc />
    public bool TryGetGlyphOutline(uint glyphId, float fontSize, DrawingPathBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Reset();
        if (glyphId is < 33 or > 126 || !float.IsFinite(fontSize) || fontSize <= 0) return false;
        builder.FillRule = DrawingFillRule.NonZero;
        float scale = fontSize / UnitsPerEm;
        char character = (char)glyphId;
        if (char.IsLower(character)) character = char.ToUpperInvariant(character);
        if (character is '0' or 'O')
        {
            builder.FillRule = DrawingFillRule.EvenOdd;
            Vector2 center = new(335 * scale, -395 * scale);
            builder.AddEllipse(new DrawingEllipse(center, 250 * scale, 355 * scale));
            builder.AddEllipse(new DrawingEllipse(center, 150 * scale, 255 * scale));
            return true;
        }
        string segments = Segments(character);
        foreach (char segment in segments)
        {
            (Vector2 start, Vector2 end, float thickness) = Segment(segment);
            AddStroke(builder, start * scale, end * scale, thickness * scale);
        }
        if (segments.Length == 0)         AddStroke(builder, new Vector2(150, -600) * scale, new Vector2(500, -600) * scale, 70 * scale);
        return true;
    }

    private static string Segments(char c) => c switch
    {
        '0' => "ACDEFG", '1' => "FG", '2' => "ABGDE", '3' => "ABGCF",
        '4' => "BCFG", '5' => "ABCGF", '6' => "ABCDEFG", '7' => "ACF",
        '8' => "ABCDEFG", '9' => "ABCFG",
        'A' => "ABCEFG", 'B' => "BCDEGHI", 'C' => "ADE", 'D' => "CDEGHI",
        'E' => "ABDEG", 'F' => "ABEG", 'G' => "ACDEFG", 'H' => "BCEFG",
        'I' => "ADHI", 'J' => "CDEF", 'K' => "BEGJK", 'L' => "DE",
        'M' => "BCEFJK", 'N' => "BCEFJK", 'O' => "ACDEFG", 'P' => "ABEFG",
        'Q' => "ACDEFGK", 'R' => "ABEFGJ", 'S' => "ABCGF", 'T' => "AHI",
        'U' => "CDEF", 'V' => "DEKL", 'W' => "CDEFKL", 'X' => "JKLM",
        'Y' => "FGHI", 'Z' => "ADLM",
        '-' or '_' or '=' or '+' or '/' or '\\' or '*' or '#' or '%' or '@' or '&' or '^' or '~' => "ABDEFGIJKL",
        '.' or ',' or ':' or ';' or '!' or '?' or '\'' or '"' or '(' or ')' or '[' or ']' or '{' or '}' or '<' or '>' or '$' or '|' => "GJ",
        _ => "ABDEFG"
    };

    private static (Vector2 Start, Vector2 End, float Thickness) Segment(char segment) => segment switch
    {
        'A' => (new Vector2(170, -750), new Vector2(500, -750), 70),
        'B' => (new Vector2(500, -710), new Vector2(500, -420), 70),
        'C' => (new Vector2(500, -370), new Vector2(500, -80), 70),
        'D' => (new Vector2(170, -40), new Vector2(500, -40), 70),
        'E' => (new Vector2(170, -370), new Vector2(170, -80), 70),
        'F' => (new Vector2(170, -710), new Vector2(170, -420), 70),
        'G' => (new Vector2(170, -395), new Vector2(500, -395), 60),
        'H' => (new Vector2(335, -750), new Vector2(335, -420), 55),
        'I' => (new Vector2(335, -395), new Vector2(335, -40), 55),
        'J' => (new Vector2(170, -710), new Vector2(500, -80), 55),
        'K' => (new Vector2(500, -710), new Vector2(170, -80), 55),
        'L' => (new Vector2(170, -710), new Vector2(500, -395), 55),
        _ => (new Vector2(500, -710), new Vector2(170, -395), 55)
    };

    private static void AddStroke(DrawingPathBuilder builder, Vector2 start, Vector2 end, float thickness)
    {
        Vector2 direction = Vector2.Normalize(end - start);
        Vector2 normal = new Vector2(-direction.Y, direction.X) * (thickness * 0.5f);
        Vector2 first = start - normal, second = end - normal, third = end + normal, fourth = start + normal;
        float area = Cross(first, second) + Cross(second, third) + Cross(third, fourth) + Cross(fourth, first);
        if (area < 0) (second, fourth) = (fourth, second);
        builder.MoveTo(first).LineTo(second).LineTo(third).LineTo(fourth).Close();
    }

    private static float Cross(Vector2 first, Vector2 second) => first.X * second.Y - first.Y * second.X;
}
