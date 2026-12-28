using System.Numerics;

namespace Aibou.Rendering.Rays;

/// <summary>Posed world-space vertex with tangent handedness in W and primary texture coordinates.</summary>
public readonly record struct RayVertex(Vector3 Position, Vector3 Normal, Vector4 Tangent, Vector2 TexCoord, Vector4 Color)
{
    internal bool IsFinite =>
        float.IsFinite(Position.X) && float.IsFinite(Position.Y) && float.IsFinite(Position.Z) &&
        float.IsFinite(Normal.X) && float.IsFinite(Normal.Y) && float.IsFinite(Normal.Z) &&
        float.IsFinite(Tangent.X) && float.IsFinite(Tangent.Y) && float.IsFinite(Tangent.Z) && float.IsFinite(Tangent.W) &&
        float.IsFinite(TexCoord.X) && float.IsFinite(TexCoord.Y) &&
        float.IsFinite(Color.X) && float.IsFinite(Color.Y) && float.IsFinite(Color.Z) && float.IsFinite(Color.W);
}
