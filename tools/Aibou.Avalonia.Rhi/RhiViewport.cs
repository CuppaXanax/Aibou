using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;

namespace Aibou.Avalonia.Rhi;

/// <summary>Inserts the presenter's live texture at this visual's position in the composition tree.</summary>
public sealed class RhiViewport : Control
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000",
        Justification = "DrawingContext.Custom transfers ownership to Avalonia's retained render node.")]
    public override void Render(DrawingContext context) => context.Custom(new Operation(new Rect(Bounds.Size)));

    private sealed class Operation(Rect rect) : ICustomDrawOperation
    {
        public Rect Bounds => rect;
        public bool HitTest(Point point) => Bounds.Contains(point);
        public bool Equals(ICustomDrawOperation? other) => other is Operation op && op.Bounds == Bounds;
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature(typeof(CanvasContext)) is not CanvasContext canvas)
            {
                throw new NotSupportedException("RhiViewport requires the Aibou render backend.");
            }
            canvas.DrawViewport(Bounds);
        }
    }
}
