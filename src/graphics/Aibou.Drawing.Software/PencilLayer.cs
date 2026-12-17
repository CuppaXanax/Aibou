using System.Collections.Immutable;

namespace Aibou.Drawing.Software;

/// <summary>Isolated marks, in deposition order. Hidden layers retain editable content.</summary>
public sealed record PencilLayer(int Id, ImmutableArray<PencilStroke> Strokes, bool Visible = true, float Opacity = 1);
