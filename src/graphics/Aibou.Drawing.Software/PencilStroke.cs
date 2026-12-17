using System.Collections.Immutable;
using System.Numerics;

namespace Aibou.Drawing.Software;

/// <summary>An editable raster mark. IDs are stable within a layer, independent of list position.</summary>
public sealed record PencilStroke(int Id, PencilBrush Brush, ImmutableArray<PencilPoint> Points)
{
    /// <summary>Fills a quadrilateral with independently editable, unevenly spaced pencil marks.
    /// Each joins corresponding positions on the two rails, with pressure and overrun variation.</summary>
    public static ImmutableArray<PencilStroke> Hatch(int firstId, PencilBrush brush, Vector2 startA,
        Vector2 endA, Vector2 startB, Vector2 endB, int count, int seed)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, 100_000);
        var strokes = ImmutableArray.CreateBuilder<PencilStroke>(count);
        for (int i = 0; i < count; i++)
        {
            uint key = (uint)seed + (uint)i * 4;
            float t = (i + .15f + .7f * PencilBrush.Random(key)) / count;
            Vector2 a = Vector2.Lerp(startA, endA, t);
            Vector2 b = Vector2.Lerp(startB, endB, t + (PencilBrush.Random(key + 1) - .5f) / count);
            float overrun = (PencilBrush.Random(key + 2) - .5f) * .12f;
            float pressure = .56f + .44f * PencilBrush.Random(key + 3);
            strokes.Add(new(checked(firstId + i), brush,
                [new(a - (b - a) * overrun, pressure), new(b + (b - a) * overrun, pressure * .8f)]));
        }

        return strokes.MoveToImmutable();
    }
}
