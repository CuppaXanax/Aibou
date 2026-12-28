using System.Numerics;

namespace Aibou.Rendering.Authoring;

/// <summary>Local coordinates shared by all layers at a texel.</summary>
public readonly record struct SurfaceInput(Vector2 UV);
