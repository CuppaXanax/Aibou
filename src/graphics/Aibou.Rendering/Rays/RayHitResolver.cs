using System.Numerics;

namespace Aibou.Rendering.Rays;

/// <summary>Resolves triangle-intersection data into a material-aware ray hit.</summary>
public static class RayHitResolver
{
    private const float DegenerateAreaSquared = 1e-20f;
    private const float MinimumGrazingCosine = 1e-4f;

    /// <summary>
    /// Resolves a ray-triangle intersection. Barycentrics are the weights of vertices B and C;
    /// vertex A receives the remaining weight.
    /// </summary>
    public static bool TryResolve(
        in RayTriangle triangle,
        in RaySegment ray,
        float distance,
        Vector2 barycentrics,
        out RayHit hit)
    {
        hit = default;
        float directionLengthSquared = ray.Direction.LengthSquared();
        if (!float.IsFinite(distance) ||
            !float.IsFinite(ray.MinDistance) || !float.IsFinite(ray.MaxDistance) ||
            ray.MinDistance < 0f || ray.MaxDistance <= ray.MinDistance ||
            distance < ray.MinDistance || distance > ray.MaxDistance ||
            !IsFinite(barycentrics) ||
            barycentrics.X < 0f || barycentrics.Y < 0f ||
            barycentrics.X + barycentrics.Y > 1f ||
            !IsFinite(ray.Origin) || !IsFinite(ray.Direction) ||
            !float.IsFinite(directionLengthSquared) || MathF.Abs(directionLengthSquared - 1f) > 1e-5f ||
            !float.IsFinite(ray.ConeWidth) || !float.IsFinite(ray.ConeSpread) ||
            ray.ConeWidth < 0f || ray.ConeSpread < 0f ||
            !triangle.A.IsFinite || !triangle.B.IsFinite || !triangle.C.IsFinite)
        {
            return false;
        }

        Vector3 edge1 = triangle.B.Position - triangle.A.Position;
        Vector3 edge2 = triangle.C.Position - triangle.A.Position;
        Vector3 cross = Vector3.Cross(edge1, edge2);
        float areaSquared = cross.LengthSquared();
        if (!IsFinite(triangle.A.Position) || !IsFinite(triangle.B.Position) ||
            !IsFinite(triangle.C.Position) || !float.IsFinite(areaSquared) ||
            areaSquared <= DegenerateAreaSquared)
        {
            return false;
        }

        Vector3 geometricNormal = cross / MathF.Sqrt(areaSquared);
        bool frontFace = Vector3.Dot(geometricNormal, ray.Direction) < 0f;
        if (!triangle.Surface.TwoSided && !frontFace)
        {
            return false;
        }

        float weightB = barycentrics.X;
        float weightC = barycentrics.Y;
        float weightA = 1f - weightB - weightC;
        Vector3 position = ray.Origin + ray.Direction * distance;
        if (!IsFinite(position))
        {
            return false;
        }

        Vector2 texCoord = Interpolate(triangle.A.TexCoord, triangle.B.TexCoord, triangle.C.TexCoord, weightA, weightB, weightC);
        Vector4 color = Interpolate(triangle.A.Color, triangle.B.Color, triangle.C.Color, weightA, weightB, weightC);
        if (!IsFinite(texCoord) || !IsFinite(color))
        {
            return false;
        }

        Vector3 normal = Interpolate(triangle.A.Normal, triangle.B.Normal, triangle.C.Normal, weightA, weightB, weightC);
        if (!TryNormalize(normal, out normal))
        {
            normal = geometricNormal;
        }

        if (Vector3.Dot(normal, geometricNormal) < 0f)
        {
            normal = -normal;
        }

        if (!frontFace)
        {
            normal = -normal;
        }

        Vector4 interpolatedTangent = Interpolate(
            triangle.A.Tangent, triangle.B.Tangent, triangle.C.Tangent, weightA, weightB, weightC);
        Vector3 tangent = new(interpolatedTangent.X, interpolatedTangent.Y, interpolatedTangent.Z);
        tangent -= normal * Vector3.Dot(normal, tangent);
        if (!TryNormalize(tangent, out tangent))
        {
            tangent = edge1 - normal * Vector3.Dot(normal, edge1);
            if (!TryNormalize(tangent, out tangent))
            {
                tangent = Perpendicular(normal);
            }
        }

        float tangentSign = interpolatedTangent.W < 0f ? -1f : 1f;
        if (!frontFace)
        {
            tangentSign = -tangentSign;
        }

        float lod = triangle.Surface.Texture is null
            ? 0f
            : ComputeTextureLod(triangle, ray, distance, geometricNormal);
        float textureAlpha = triangle.Surface.Texture?.Sample(texCoord, lod) ?? 1f;
        float alpha = Math.Clamp(triangle.Surface.Alpha, 0f, 1f) * textureAlpha;
        if (!float.IsFinite(alpha) || !float.IsFinite(triangle.Surface.AlphaCutoff) ||
            alpha < Math.Clamp(triangle.Surface.AlphaCutoff, 0f, 1f))
        {
            return false;
        }

        hit = new RayHit(
            triangle.InstanceId,
            triangle.PrimitiveIndex,
            triangle.Surface.MaterialId,
            distance,
            barycentrics,
            position,
            geometricNormal,
            normal,
            new Vector4(tangent, tangentSign),
            texCoord,
            color,
            frontFace,
            lod,
            alpha);
        return true;
    }

    private static float ComputeTextureLod(
        in RayTriangle triangle,
        in RaySegment ray,
        float distance,
        Vector3 geometricNormal)
    {
        RayAlphaTexture texture = triangle.Surface.Texture!;
        Vector3 edge1 = triangle.B.Position - triangle.A.Position;
        Vector3 edge2 = triangle.C.Position - triangle.A.Position;
        Vector2 deltaUv1 = triangle.B.TexCoord - triangle.A.TexCoord;
        Vector2 deltaUv2 = triangle.C.TexCoord - triangle.A.TexCoord;
        float g11 = Vector3.Dot(edge1, edge1);
        float g12 = Vector3.Dot(edge1, edge2);
        float g22 = Vector3.Dot(edge2, edge2);
        float determinant = g11 * g22 - g12 * g12;
        if (!float.IsFinite(determinant) || determinant <= DegenerateAreaSquared)
        {
            return 0f;
        }

        Vector3 gradU = edge1 * ((deltaUv1.X * g22 - deltaUv2.X * g12) / determinant) +
                        edge2 * ((deltaUv2.X * g11 - deltaUv1.X * g12) / determinant);
        Vector3 gradV = edge1 * ((deltaUv1.Y * g22 - deltaUv2.Y * g12) / determinant) +
                        edge2 * ((deltaUv2.Y * g11 - deltaUv1.Y * g12) / determinant);
        if (!IsFinite(gradU) || !IsFinite(gradV))
        {
            return 0f;
        }

        Vector3 tangent = edge1 - geometricNormal * Vector3.Dot(edge1, geometricNormal);
        if (!TryNormalize(tangent, out tangent))
        {
            tangent = Perpendicular(geometricNormal);
        }

        Vector3 bitangent = Vector3.Cross(geometricNormal, tangent);
        float duT = Vector3.Dot(gradU, tangent) * texture.Width;
        float dvT = Vector3.Dot(gradV, tangent) * texture.Height;
        float duB = Vector3.Dot(gradU, bitangent) * texture.Width;
        float dvB = Vector3.Dot(gradV, bitangent) * texture.Height;
        float footprintScale = LargestSingularValue(duT, dvT, duB, dvB);

        float rayLength = ray.Direction.Length();
        float traveledDistance = MathF.Abs(distance) * rayLength;
        float coneWidth = MathF.Max(0f, ray.ConeWidth + traveledDistance * ray.ConeSpread);
        float incidence = MathF.Abs(Vector3.Dot(geometricNormal, ray.Direction) / rayLength);
        if (!float.IsFinite(footprintScale) || !float.IsFinite(coneWidth) ||
            !float.IsFinite(incidence) || rayLength <= 0f)
        {
            return 0f;
        }

        float footprint = coneWidth * footprintScale / MathF.Max(incidence, MinimumGrazingCosine);
        if (!float.IsFinite(footprint) || footprint <= 1f)
        {
            return 0f;
        }

        return Math.Clamp(MathF.Log2(footprint), 0f, texture.MipCount - 1f);
    }

    private static float LargestSingularValue(float a, float b, float c, float d)
    {
        float trace = a * a + b * b + c * c + d * d;
        float determinant = a * d - b * c;
        float discriminant = MathF.Max(0f, trace * trace - 4f * determinant * determinant);
        return MathF.Sqrt(MathF.Max(0f, (trace + MathF.Sqrt(discriminant)) * 0.5f));
    }

    private static Vector3 Perpendicular(Vector3 normal)
    {
        Vector3 axis = MathF.Abs(normal.X) < 0.8f ? Vector3.UnitX : Vector3.UnitY;
        Vector3 tangent = Vector3.Cross(axis, normal);
        return TryNormalize(tangent, out tangent) ? tangent : Vector3.UnitZ;
    }

    private static bool TryNormalize(Vector3 value, out Vector3 normalized)
    {
        float lengthSquared = value.LengthSquared();
        if (!float.IsFinite(lengthSquared) || lengthSquared <= 1e-20f)
        {
            normalized = default;
            return false;
        }

        normalized = value / MathF.Sqrt(lengthSquared);
        return IsFinite(normalized);
    }

    private static bool IsFinite(Vector2 value) => float.IsFinite(value.X) && float.IsFinite(value.Y);

    private static bool IsFinite(Vector4 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z) && float.IsFinite(value.W);

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    private static Vector2 Interpolate(Vector2 a, Vector2 b, Vector2 c, float wa, float wb, float wc) =>
        a * wa + b * wb + c * wc;

    private static Vector3 Interpolate(Vector3 a, Vector3 b, Vector3 c, float wa, float wb, float wc) =>
        a * wa + b * wb + c * wc;

    private static Vector4 Interpolate(Vector4 a, Vector4 b, Vector4 c, float wa, float wb, float wc) =>
        a * wa + b * wb + c * wc;
}
