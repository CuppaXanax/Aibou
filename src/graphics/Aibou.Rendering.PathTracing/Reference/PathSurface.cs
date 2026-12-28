using System.Numerics;
using Aibou.Rendering.Rays;
using Aibou.Rendering.PathTracing.Shaders.Modules;
using Aibou.Shaders;

namespace Aibou.Rendering.Reference;

/// <summary>Runs the shared path surface shader functions on the CPU.</summary>
internal static class PathSurface
{
    internal static Vector3 DecodeAuthoredColor(Vector4 sample) =>
        ToVector3(PathSurfaceModule.DecodeAuthoredColor(new Float3(sample.X, sample.Y, sample.Z)));

    /// <summary>
    /// Packs the mean tangent as an angle in the plane of the mean normal. Path data has no room for a tangent per vertex,
    /// so the tangent is constant across a triangle.
    /// </summary>
    internal static float PackTangent(in RayTriangle triangle)
    {
        Vector4 sum = triangle.A.Tangent + triangle.B.Tangent + triangle.C.Tangent;
        Vector3 tangent = new(sum.X, sum.Y, sum.Z);
        Vector3 normal = triangle.A.Normal + triangle.B.Normal + triangle.C.Normal;
        if (tangent.LengthSquared() < 1e-8f || normal.LengthSquared() < 1e-8f)
        {
            return PathSurfaceModule.NoTangent;
        }

        float angle = TangentAngle(tangent, Vector3.Normalize(normal));
        return triangle.A.Tangent.W < 0f ? angle + PathSurfaceModule.NegativeTangentOffset : angle;
    }

    internal static float TangentAngle(Vector3 tangent, Vector3 unitNormal)
    {
        Vector3 axis = ToVector3(PathSurfaceModule.TangentAxis(ToFloat3(unitNormal)));
        return MathF.Atan2(Vector3.Dot(tangent, Vector3.Cross(unitNormal, axis)), Vector3.Dot(tangent, axis));
    }

    /// <summary>Applies a material normal map to a hit normal that faces the viewer.</summary>
    internal static Vector3 MapNormal(in RayTriangle triangle, in PathMaterial material, Vector3 normal, Vector2 uv, Vector3 view)
    {
        if (material.NormalTexture is not { } texture)
        {
            return normal;
        }

        Vector4 sample = texture.Sample(uv);
        Vector3 facing = Vector3.Dot(normal, view) < 0f ? -normal : normal;
        Float3 mapped = PathSurfaceModule.ApplyNormalMap(
            ToFloat3(facing),
            ToFloat3(triangle.A.Normal + triangle.B.Normal + triangle.C.Normal),
            PackTangent(in triangle),
            new Float3(sample.X, sample.Y, sample.Z),
            material.NormalScale);
        return ToVector3(PathSurfaceModule.FaceViewer(mapped, ToFloat3(view)));
    }

    /// <summary>Returns the toon sun reflectance, normalized like a BRDF multiplied by its cosine.</summary>
    internal static Vector3 EvaluateToonSun(in PathMaterial material, Vector3 color, float nDotL, float nDotV) =>
        ToVector3(PathSurfaceModule.EvaluateToonSun(
            ToFloat3(color), ToFloat3(material.ShadeColor), ToFloat3(material.RimColor),
            material.ShadeShift, material.Toony, material.RimPower, nDotL, nDotV, 1f));

    /// <summary>Returns the toon sun reflectance of a fully shadowed surface.</summary>
    internal static Vector3 EvaluateToonShade(in PathMaterial material) => material.ShadeColor / MathF.PI;

    internal static Float3 ToFloat3(Vector3 value) => new(value.X, value.Y, value.Z);

    internal static Vector3 ToVector3(Float3 value) => new(value.x, value.y, value.z);
}