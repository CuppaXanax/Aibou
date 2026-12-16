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
        if (glyphId is < 32 or > 126)
        {
            return default;
        }

        float scale = fontSize / UnitsPerEm;
        if (glyphId == 32)
        {
            return new DrawingGlyphMetrics(360 * scale, Vector2.Zero, default);
        }

        float width = glyphId is 'I' or '!' or '|' or '.' or ',' or ':' or ';' ? 350 : 650;
        DrawingRect bounds = new(50 * scale, -760 * scale, (width - 100) * scale, 680 * scale);
        return new DrawingGlyphMetrics(width * scale, new Vector2(bounds.X, bounds.Y), bounds);
    }

    /// <inheritdoc />
    public bool TryGetGlyphOutline(uint glyphId, float fontSize, DrawingPathBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Reset();
        if (glyphId is < 33 or > 126 || !float.IsFinite(fontSize) || fontSize <= 0)
        {
            return false;
        }

        builder.FillRule = DrawingFillRule.NonZero;
        float scale = fontSize / UnitsPerEm;
        char character = (char)glyphId;
        if (char.IsLower(character))
        {
            character = char.ToUpperInvariant(character);
        }

        if (character is '0' or 'O')
        {
            builder.FillRule = DrawingFillRule.EvenOdd;
            Vector2 center = new(335 * scale, -395 * scale);
            builder.AddEllipse(new DrawingEllipse(center, 225 * scale, 345 * scale));
            builder.AddEllipse(new DrawingEllipse(center, 145 * scale, 265 * scale));
            return true;
        }

        const float t = 72f;
        (float X0, float Y0, float X1, float Y1)[] strokes = GetGlyphStrokes(character);
        for (int i = 0; i < strokes.Length; i++)
        {
            var s = strokes[i];
            AddStroke(builder, new Vector2(s.X0, s.Y0) * scale, new Vector2(s.X1, s.Y1) * scale, t * scale);
        }
        return true;
    }

    private static (float X0, float Y0, float X1, float Y1)[] GetGlyphStrokes(char c) => c switch
    {
        // Coordinates: X in [110..550], Y in [-740 (top) .. -50 (baseline)]
        '1' => [(330, -740, 330, -50), (210, -640, 330, -740), (200, -50, 460, -50)],
        '2' => [(130, -740, 520, -740), (520, -740, 520, -400), (520, -400, 130, -400), (130, -400, 130, -50), (130, -50, 530, -50)],
        '3' => [(130, -740, 520, -740), (520, -740, 520, -50), (190, -400, 520, -400), (130, -50, 520, -50)],
        '4' => [(140, -740, 140, -390), (140, -390, 530, -390), (470, -740, 470, -50)],
        '5' => [(520, -740, 140, -740), (140, -740, 140, -410), (140, -410, 520, -410), (520, -410, 520, -50), (520, -50, 130, -50)],
        '6' => [(510, -740, 140, -740), (140, -740, 140, -50), (140, -400, 520, -400), (520, -400, 520, -50), (520, -50, 140, -50)],
        '7' => [(130, -740, 530, -740), (530, -740, 260, -50)],
        '8' => [(140, -740, 520, -740), (520, -740, 520, -50), (520, -50, 140, -50), (140, -50, 140, -740), (140, -400, 520, -400)],
        '9' => [(140, -740, 520, -740), (520, -740, 520, -50), (140, -740, 140, -400), (140, -400, 520, -400), (140, -50, 520, -50)],
        'A' => [(120, -50, 330, -740), (330, -740, 540, -50), (195, -290, 465, -290)],
        'B' => [(140, -740, 140, -50), (140, -740, 470, -740), (470, -740, 470, -410), (140, -410, 510, -410), (510, -410, 510, -50), (140, -50, 510, -50)],
        'C' => [(520, -740, 150, -740), (150, -740, 150, -50), (150, -50, 520, -50)],
        'D' => [(140, -740, 140, -50), (140, -740, 410, -740), (410, -740, 530, -580), (530, -580, 530, -210), (530, -210, 410, -50), (410, -50, 140, -50)],
        'E' => [(140, -740, 140, -50), (140, -740, 520, -740), (140, -400, 460, -400), (140, -50, 520, -50)],
        'F' => [(140, -740, 140, -50), (140, -740, 520, -740), (140, -400, 450, -400)],
        'G' => [(520, -740, 150, -740), (150, -740, 150, -50), (150, -50, 520, -50), (520, -50, 520, -370), (340, -370, 520, -370)],
        'H' => [(140, -740, 140, -50), (520, -740, 520, -50), (140, -400, 520, -400)],
        'I' => [(175, -740, 175, -50), (95, -740, 255, -740), (95, -50, 255, -50)],
        'J' => [(470, -740, 470, -50), (470, -50, 150, -50), (150, -50, 150, -240)],
        'K' => [(140, -740, 140, -50), (520, -740, 150, -380), (240, -460, 530, -50)],
        'L' => [(150, -740, 150, -50), (150, -50, 520, -50)],
        'M' => [(120, -50, 120, -740), (120, -740, 330, -340), (330, -340, 540, -740), (540, -740, 540, -50)],
        'N' => [(140, -50, 140, -740), (140, -740, 520, -50), (520, -50, 520, -740)],
        'P' => [(140, -740, 140, -50), (140, -740, 510, -740), (510, -740, 510, -380), (510, -380, 140, -380)],
        'Q' => [(140, -740, 520, -740), (520, -740, 520, -50), (520, -50, 140, -50), (140, -50, 140, -740), (360, -230, 560, -20)],
        'R' => [(140, -740, 140, -50), (140, -740, 510, -740), (510, -740, 510, -390), (510, -390, 140, -390), (330, -390, 530, -50)],
        'S' => [(520, -740, 140, -740), (140, -740, 140, -400), (140, -400, 520, -400), (520, -400, 520, -50), (520, -50, 140, -50)],
        'T' => [(110, -740, 550, -740), (330, -740, 330, -50)],
        'U' => [(140, -740, 140, -50), (140, -50, 520, -50), (520, -50, 520, -740)],
        'V' => [(120, -740, 330, -50), (330, -50, 540, -740)],
        'W' => [(100, -740, 200, -50), (200, -50, 330, -440), (330, -440, 460, -50), (460, -50, 560, -740)],
        'X' => [(130, -740, 530, -50), (530, -740, 130, -50)],
        'Y' => [(130, -740, 330, -390), (530, -740, 330, -390), (330, -390, 330, -50)],
        'Z' => [(130, -740, 530, -740), (530, -740, 130, -50), (130, -50, 530, -50)],
        '-' => [(160, -395, 500, -395)],
        '+' => [(160, -395, 500, -395), (330, -565, 330, -225)],
        '/' => [(170, -50, 490, -740)],
        '.' => [(140, -110, 210, -110)],
        '!' => [(175, -740, 175, -240), (175, -130, 175, -60)],
        ':' => [(175, -540, 175, -470), (175, -180, 175, -110)],
        '|' => [(175, -740, 175, -50)],
        _ => [(260, -430, 400, -430), (260, -360, 400, -360)]
    };

    private static void AddStroke(DrawingPathBuilder builder, Vector2 start, Vector2 end, float thickness)
    {
        Vector2 direction = Vector2.Normalize(end - start);
        Vector2 normal = new Vector2(-direction.Y, direction.X) * (thickness * 0.5f);
        Vector2 first = start - normal, second = end - normal, third = end + normal, fourth = start + normal;
        float area = Cross(first, second) + Cross(second, third) + Cross(third, fourth) + Cross(fourth, first);
        if (area < 0)
        {
            (second, fourth) = (fourth, second);
        }

        builder.MoveTo(first).LineTo(second).LineTo(third).LineTo(fourth).Close();
    }

    private static float Cross(Vector2 first, Vector2 second) => first.X * second.Y - first.Y * second.X;
}
