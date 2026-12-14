namespace Aibou.Drawing;

internal enum DrawingCommandKind : byte
{
    Save, Restore, Translate, Rotate, Scale, Skew, SetTransform, Transform, ClipRect, ClipPath, PushLayer, PopLayer, Clear,
    FillRect, StrokeRect, FillRoundedRect, StrokeRoundedRect, FillEllipse, StrokeEllipse, DrawLine, FillPath, StrokePath,
    DrawImage, DrawGlyphRun, DrawDisplayList
}
