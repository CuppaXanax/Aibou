using Aibou.Drawing;

namespace Aibou.Animation.Vector;

/// <summary>Splits or extracts a single drawing contour by normalized arc-length positions.</summary>
public static class VectorContourSplitter
{
    /// <summary>Splits a contour at ordered normalized distances and returns open line-path pieces.</summary>
    /// <param name="path">The source contour in top-left pixel coordinates.</param>
    /// <param name="splitFractions">Strictly increasing split locations in (0, 1).</param>
    /// <returns>One more path than the number of split fractions.</returns>
    public static DrawingPath[] Split(DrawingPath path, ReadOnlySpan<float> splitFractions)
    {
        ArgumentNullException.ThrowIfNull(path);
        ValidateContour(path);
        float previous = 0;
        for (int i = 0; i < splitFractions.Length; i++)
        {
            float fraction = splitFractions[i];
            if (!float.IsFinite(fraction) || fraction <= previous || fraction >= 1)
            {
                throw new ArgumentException("Split fractions must be finite, strictly increasing, and in (0, 1).", nameof(splitFractions));
            }
            previous = fraction;
        }

        DrawingPathMeasurer measurer = new(path);
        DrawingPath[] result = new DrawingPath[splitFractions.Length + 1];
        float start = 0;
        for (int i = 0; i < result.Length; i++)
        {
            float end = i < splitFractions.Length ? splitFractions[i] : 1;
            result[i] = ExtractValidated(path, measurer, start, end);
            start = end;
        }
        return result;
    }

    /// <summary>Extracts one open contour interval by normalized arc-length.</summary>
    /// <param name="path">The source contour in top-left pixel coordinates.</param>
    /// <param name="startFraction">Interval start in [0, 1).</param>
    /// <param name="endFraction">Interval end in (0, 1].</param>
    public static DrawingPath Extract(DrawingPath path, float startFraction, float endFraction)
    {
        ArgumentNullException.ThrowIfNull(path);
        ValidateContour(path);
        if (!float.IsFinite(startFraction) || !float.IsFinite(endFraction) ||
            startFraction < 0 || endFraction > 1 || startFraction >= endFraction)
        {
            throw new ArgumentOutOfRangeException(nameof(startFraction), "Extraction range must be finite, increasing, and within [0, 1].");
        }

        return ExtractValidated(path, new DrawingPathMeasurer(path), startFraction, endFraction);
    }

    private static DrawingPath ExtractValidated(DrawingPath source, DrawingPathMeasurer measurer, float start, float end)
    {
        DrawingPath extracted = measurer.Trim(start * measurer.TotalLength, end * measurer.TotalLength);
        DrawingPathBuilder builder = new() { FillRule = source.FillRule };
        ReadOnlySpan<DrawingPathVerb> verbs = extracted.Verbs.Span;
        ReadOnlySpan<System.Numerics.Vector2> points = extracted.Points.Span;
        int point = 0;
        foreach (DrawingPathVerb verb in verbs)
        {
            switch (verb)
            {
                case DrawingPathVerb.MoveTo:
                    builder.MoveTo(points[point++]);
                    break;
                case DrawingPathVerb.LineTo:
                    builder.LineTo(points[point++]);
                    break;
            }
        }
        return builder.Build();
    }

    private static void ValidateContour(DrawingPath path)
    {
        DrawingContour[] contours = DrawingPathFlattener.Flatten(path);
        if (contours.Length != 1)
        {
            throw new ArgumentException("Contour splitting requires exactly one contour.", nameof(path));
        }

        DrawingPathMeasurer measurer = new(path);
        if (measurer.TotalLength <= 0)
        {
            throw new ArgumentException("Contour splitting requires non-zero path length.", nameof(path));
        }
    }
}
