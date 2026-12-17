using System.Numerics;
using Aibou.Animation.Vector;
using Aibou.Drawing;

internal static class EyeStudy
{
    public static void Write(string output)
    {
        const int width = 320, height = 172, frames = 8, fps = 12;
        var skin = DrawingBrush.Solid(new DrawingColor(.98f, .67f, .48f));
        var ink = DrawingBrush.Solid(new DrawingColor(.035f, .015f, .045f));
        var light = DrawingBrush.Solid(DrawingColor.White);
        var builder = new VectorInbetweenBuilder("eye", width, height, fps, frames);
        DrawingPath closed = VectorSvgImporter.ParsePath("M48 102 C112 140 210 140 272 102");
        DrawingPath open = VectorSvgImporter.ParsePath("M48 102 C112 32 210 32 272 102");

        void Still(string name, DrawingPath path, DrawingBrush fill) =>
            builder.AddContour(name, path, path, fill);

        Still("white", DrawingPath.CreateRect(new(0, 0, width, height)), light);
        Still("iris", DrawingPath.CreateCircle(new(160, 87), 48), ink);
        Still("teal", DrawingPath.CreateCircle(new(160, 87), 43),
            DrawingBrush.Solid(new DrawingColor(.025f, .36f, .39f)));
        Still("pupil", DrawingPath.CreateCircle(new(160, 84), 26), ink);
        Still("reflection", DrawingPath.CreateCircle(new(137, 68), 10), light);
        builder.SetVisibility("reflection", 4, frames);
        Still("lower", VectorSvgImporter.ParsePath("M48 102 C112 140 210 140 272 102 H320 V172 H0 V102 Z"), skin);
        Still("lower-ink", Taper(closed, 4), ink);
        builder.AddContour("lid",
            VectorSvgImporter.ParsePath("M48 102 C112 140 210 140 272 102 H320 V0 H0 V102 Z"),
            VectorSvgImporter.ParsePath("M48 102 C112 32 210 32 272 102 H320 V0 H0 V102 Z"),
            skin, 1, 6);
        var resting = Taper(closed, 11);
        var raised = Taper(open, 11);
        builder.AddContour("lash", resting, raised, ink, 1, 6, samplesPerLandmarkSpan: 64)
            .AddLandmark("lash", "tip", TipFraction(resting), TipFraction(raised));
        builder.AddContour("brow",
            VectorSvgImporter.ParsePath("M70 62 Q160 36 246 56 Q167 53 70 62Z"),
            VectorSvgImporter.ParsePath("M70 42 Q154 -2 246 32 Q167 15 70 42Z"), ink, 0, 5);

        var movie = new VectorMovie([builder.Bake()]);
        using var stream = File.Create(output);
        VectorPreviewRenderer.WriteContactSheetPng(stream, Enumerable.Range(0, frames).ToArray(),
            (canvas, frame) => movie.Draw("eye", canvas, frame / (float)fps),
            new VectorContactSheetOptions { CellWidth = width, CellHeight = height, Columns = 4 });
    }

    private static float TipFraction(DrawingPath outline)
    {
        var points = outline.Contours[0].Span;
        float length = 0, tip = 0, right = points[0].X;
        for (int i = 1; i < points.Length; i++)
        {
            length += Vector2.Distance(points[i - 1], points[i]);
            if (points[i].X > right)
            {
                right = points[i].X;
                tip = length;
            }
        }
        return tip / length;
    }

    private static DrawingPath Taper(DrawingPath curve, float width)
    {
        int count = curve.Contours[0].Span.Length;
        float[] widths = new float[count];
        for (int i = 0; i < count; i++)
        {
            widths[i] = 1 + width * MathF.Sin(MathF.PI * i / (count - 1));
        }
        return VectorInkOutline.Create(curve, widths, lineCap: DrawingLineCap.Round);
    }
}
