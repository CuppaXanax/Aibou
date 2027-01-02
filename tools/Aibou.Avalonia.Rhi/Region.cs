using Aibou.Drawing;
using Avalonia;
using Avalonia.Platform;

namespace Aibou.Avalonia.Rhi;

internal sealed class Region : IPlatformRenderInterfaceRegion
{
    public IList<LtrbPixelRect> Rects { get; } = new List<LtrbPixelRect>();
    public bool IsEmpty => Rects.Count == 0;
    public LtrbPixelRect Bounds { get; private set; }
    public void AddRect(LtrbPixelRect rect)
    {
        if (rect.Left >= rect.Right || rect.Top >= rect.Bottom)
        {
            return;
        }
        Bounds = IsEmpty ? rect : new LtrbPixelRect
        {
            Left = Math.Min(rect.Left, Bounds.Left), Right = Math.Max(rect.Right, Bounds.Right),
            Top = Math.Min(rect.Top, Bounds.Top), Bottom = Math.Max(rect.Bottom, Bounds.Bottom)
        };
        Rects.Add(rect);
    }
    public bool Contains(Point point) => Rects.Any(r => point.X >= r.Left && point.Y >= r.Top &&
        point.X < r.Right && point.Y < r.Bottom);
    public bool Intersects(LtrbRect rect) => Rects.Any(r => rect.Left < r.Right && rect.Right > r.Left &&
        rect.Top < r.Bottom && rect.Bottom > r.Top);
    public void Reset()
    {
        Rects.Clear();
        Bounds = default;
    }
    public void Dispose() => Reset();

    public static PathGeometry Geometry(IPlatformRenderInterfaceRegion region)
    {
        var builder = new DrawingPathBuilder { FillRule = DrawingFillRule.NonZero };
        foreach (var r in region.Rects)
        {
            builder.AddRect(new DrawingRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top));
        }
        return new PathGeometry(builder.Build());
    }
}
