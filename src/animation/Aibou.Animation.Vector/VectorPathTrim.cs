using System.Numerics;
using Aibou.Drawing;

namespace Aibou.Animation.Vector;

/// <summary>Authoring-time path trimming and dash helpers.</summary>
public static class VectorPathTrim
{
    /// <summary>Returns path geometry between normalized distances, wrapping when offset crosses the seam.</summary>
    public static DrawingPath Apply(DrawingPath path, float start, float end, float offset = 0)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!float.IsFinite(start) || !float.IsFinite(end) || !float.IsFinite(offset) ||
            start is < 0 or > 1 || end is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(start), "Trim values must be finite fractions in [0, 1].");
        }

        DrawingPathMeasurer measurer = new(path);
        float length = measurer.TotalLength;
        if (length <= 0 || MathF.Abs(end - start) <= 1e-6f)
        {
            return DrawingPath.CreatePolyline([]);
        }

        float from = (start + offset) % 1;
        if (from < 0)
        {
            from += 1;
        }

        float amount = end - start;
        if (amount < 0)
        {
            amount += 1;
        }

        float to = from + amount;
        if (to <= 1)
        {
            return measurer.Trim(from * length, to * length);
        }

        DrawingPath first = measurer.Trim(from * length, length);
        DrawingPath second = measurer.Trim(0, (to - 1) * length);
        DrawingPathBuilder builder = new();
        Append(first);
        Append(second);
        return builder.Build();

        void Append(DrawingPath segment)
        {
            ReadOnlySpan<DrawingPathVerb> verbs = segment.Verbs.Span;
            ReadOnlySpan<Vector2> points = segment.Points.Span;
            int point = 0;
            foreach (DrawingPathVerb verb in verbs)
            {
                if (verb == DrawingPathVerb.MoveTo)
                {
                    builder.MoveTo(points[point++]);
                }
                else if (verb == DrawingPathVerb.LineTo)
                {
                    builder.LineTo(points[point++]);
                }
            }
        }
    }
}
