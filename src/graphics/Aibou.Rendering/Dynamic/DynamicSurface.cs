using System.Numerics;

namespace Aibou.Rendering.Dynamic;

/// <summary>Optical overrides for a path material. Absorption is per metre; closed glass needs two-sided triangles.</summary>
public readonly record struct DynamicSurface(
    uint MaterialId,
    float Opacity = 1f,
    float IndexOfRefraction = 1f,
    Vector3 Absorption = default,
    bool Planar = false);
