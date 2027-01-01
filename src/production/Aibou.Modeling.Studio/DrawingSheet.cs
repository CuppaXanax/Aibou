namespace Aibou.Modeling.Studio;

/// <summary>Calibrated vertical landmark, eye line and portrait columns (yaw degrees, centre, inclusive start, exclusive end).</summary>
public sealed record DrawingSheet(double Scale, double Baseline, double BaselineY, float EyeY,
    (float Degrees, int Center, int Start, int End)[] Columns)
{
    /// <summary>Nearest measured yaw, preferring the profile over the three-quarter view on a tie.</summary>
    public float Nearest(float yaw) => Columns.OrderBy(c => Math.Abs(c.Degrees - Math.Abs(yaw))).ThenByDescending(c => c.Degrees).First().Degrees;

    /// <summary>Writes a side-by-side comparison and overlay; always names the actual drawing angle.</summary>
    public string Compare(StudioView view, Photo shot, string source, string path)
    {
        float nearest = Nearest(view.Degrees);
        var column = Columns.Single(c => c.Degrees == nearest);
        int size = shot.Size;
        double span = view.Height / Scale;
        bool mirror = view.Degrees < 0;
        double center = column.Center + view.CenterX / Scale * (mirror ? -1 : 1);
        Photo drawing = Photo.Crop(source, size, center, Baseline - (view.CenterY - BaselineY) / Scale, span, mirror);
        for (int i = 0; i < size; i++)
        {
            double x = center + (i + .5 - size * .5) * span / size * (mirror ? -1 : 1);
            if (x >= column.Start && x < column.End)
            {
                continue;
            }
            for (int j = 0; j < size; j++)
            {
                drawing.Pixels.AsSpan(0, 4).CopyTo(drawing.Pixels.AsSpan((j * size + i) * 4, 4));
            }
        }
        double error = shot.Compare(drawing, path);
        int row = (int)(size * (.5f - (EyeY - view.CenterY) / view.Height));
        string width = "";
        if ((uint)row < size)
        {
            (int left, int right) = shot.SpanAt(row);
            (int drawLeft, int drawRight) = drawing.SpanAt(row);
            if (left >= 0 && drawLeft >= 0)
            {
                float delta = (right - left - drawRight + drawLeft) * view.Height * 1000 / size;
                width = $", eye-level width Δ {delta:+0.0;-0.0;0} mm";
            }
        }
        string label = Math.Abs(view.Degrees) == nearest ? "drawing" : "proxy drawing";
        return $"; {label} {nearest}°{(mirror ? " mirrored" : "")}{width}, RGB MAE {error:F1}";
    }
}
