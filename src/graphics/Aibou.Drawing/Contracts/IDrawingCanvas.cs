using System.Numerics;

namespace Aibou.Drawing;

/// <summary>Device-independent 2D drawing command sink.</summary>
public interface IDrawingCanvas : IDisposable
{
    /// <summary>Gets or sets the current global opacity.</summary>
    float Opacity { get; set; }
    /// <summary>Gets or sets the current blending operation.</summary>
    DrawingBlendMode BlendMode { get; set; }
    /// <summary>Gets or sets edge antialiasing.</summary>
    DrawingAntialiasMode AntialiasMode { get; set; }
    /// <summary>Gets or sets image sampling.</summary>
    DrawingSamplingMode SamplingMode { get; set; }
    /// <summary>Saves drawing state.</summary>
    void Save();
    /// <summary>Restores previously saved drawing state.</summary>
    void Restore();
    /// <summary>Applies a translation.</summary>
    void Translate(float x, float y);
    /// <summary>Applies a rotation in radians.</summary>
    void Rotate(float radians);
    /// <summary>Applies a scale.</summary>
    void Scale(float x, float y);
    /// <summary>Applies a skew in radians.</summary>
    void Skew(float xRadians, float yRadians);
    /// <summary>Replaces the current transform.</summary>
    void SetTransform(Matrix3x2 transform);
    /// <summary>Concatenates a transform.</summary>
    void Transform(Matrix3x2 transform);
    /// <summary>Intersects the current clip with a rectangle.</summary>
    void ClipRect(DrawingRect rect);
    /// <summary>Intersects the current clip with a path.</summary>
    void ClipPath(DrawingPath path);
    /// <summary>Starts an isolated layer.</summary>
    void PushLayer(in DrawingLayerDesc description);
    /// <summary>Composites and closes the current layer.</summary>
    void PopLayer();
    /// <summary>Clears the current target.</summary>
    void Clear(DrawingColor color);
    /// <summary>Fills a rectangle.</summary>
    void FillRect(DrawingRect rect, DrawingBrush brush);
    /// <summary>Strokes a rectangle.</summary>
    void StrokeRect(DrawingRect rect, DrawingBrush brush, in DrawingStrokeStyle style);
    /// <summary>Fills a rounded rectangle.</summary>
    void FillRoundedRect(DrawingRoundedRect rect, DrawingBrush brush);
    /// <summary>Strokes a rounded rectangle.</summary>
    void StrokeRoundedRect(DrawingRoundedRect rect, DrawingBrush brush, in DrawingStrokeStyle style);
    /// <summary>Fills an ellipse.</summary>
    void FillEllipse(DrawingEllipse ellipse, DrawingBrush brush);
    /// <summary>Strokes an ellipse.</summary>
    void StrokeEllipse(DrawingEllipse ellipse, DrawingBrush brush, in DrawingStrokeStyle style);
    /// <summary>Draws a stroked line segment.</summary>
    void DrawLine(Vector2 start, Vector2 end, DrawingBrush brush, in DrawingStrokeStyle style);
    /// <summary>Fills a path.</summary>
    void FillPath(DrawingPath path, DrawingBrush brush);
    /// <summary>Fills a path using optional pre-tessellated geometry.</summary>
    void FillPath(DrawingPath path, DrawingBrush brush, DrawingMesh2D? preTessellatedMesh) => FillPath(path, brush);
    /// <summary>Strokes a path.</summary>
    void StrokePath(DrawingPath path, DrawingBrush brush, in DrawingStrokeStyle style);
    /// <summary>Strokes a path using optional pre-tessellated geometry.</summary>
    void StrokePath(DrawingPath path, DrawingBrush brush, in DrawingStrokeStyle style, DrawingMesh2D? preTessellatedMesh) =>
        StrokePath(path, brush, style);
    /// <summary>Draws an image into a destination rectangle.</summary>
    void DrawImage(IDrawingImage image, DrawingRect source, DrawingRect destination, float opacity = 1);
    /// <summary>Draws a shaped glyph run.</summary>
    void DrawGlyphRun(DrawingGlyphRun glyphRun, Vector2 origin, DrawingBrush brush);
    /// <summary>Replays a display list.</summary>
    void DrawDisplayList(DrawingDisplayList displayList);
}
