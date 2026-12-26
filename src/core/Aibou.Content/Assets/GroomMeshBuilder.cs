using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Content.Assets;

/// <summary>
/// Builds a renderable, skinned <see cref="AibouMesh"/> with multi-tier LODs, area-preserving strand width
/// compensation, strand tangent flow, and per-vertex clump self-shadowing from an <see cref="AibouGroom"/>.
/// </summary>
public static class GroomMeshBuilder
{
    private const float MinSelfShadowTransmittance = 0.22f;

    /// <summary>Builds an indexed, multi-LOD <see cref="AibouMesh"/> from the given groom asset.</summary>
    public static AibouMesh BuildMesh(AibouGroom groom)
    {
        ArgumentNullException.ThrowIfNull(groom);
        groom.Validate();

        GroomLodLevel[] lods = groom.Lods.Length > 0
            ? groom.Lods
            : AibouGroom.CreateDefaultLods(groom.Representation);

        // Compute clump centroids for deterministic clump self-shadowing.
        var clumpCounts = new Dictionary<int, int>();
        var clumpCentroids = new Dictionary<int, Vector3>();
        AccumulateClumpStats(groom, clumpCounts, clumpCentroids);

        var vertices = new List<AibouVertex>(512);
        var indices = new List<uint>(1024);
        var meshLods = new MeshLod[lods.Length];

        Vector3 minBounds = new(float.PositiveInfinity);
        Vector3 maxBounds = new(float.NegativeInfinity);

        for (int lodIdx = 0; lodIdx < lods.Length; lodIdx++)
        {
            GroomLodLevel lod = lods[lodIdx];
            uint indexOffset = (uint)indices.Count;
            bool emitCards = (lod.UseCards && groom.Cards.Length > 0) ||
                             (groom.Strands.Length == 0 && groom.Cards.Length > 0);

            if (emitCards)
            {
                EmitCards(groom, lod, clumpCounts, clumpCentroids, vertices, indices, ref minBounds, ref maxBounds);
            }
            else
            {
                EmitStrands(groom, lod, clumpCounts, clumpCentroids, vertices, indices, ref minBounds, ref maxBounds);
            }

            uint indexCount = (uint)indices.Count - indexOffset;
            meshLods[lodIdx] = new MeshLod
            {
                LodIndex = lod.LodIndex,
                MaxScreenSpaceError = lod.MaxScreenSpaceError,
                IndexOffset = indexOffset,
                IndexCount = indexCount
            };
        }

        if (!float.IsFinite(minBounds.X))
        {
            minBounds = Vector3.Zero;
            maxBounds = Vector3.Zero;
        }

        return new AibouMesh
        {
            Name = string.IsNullOrEmpty(groom.Name) ? "GroomMesh" : groom.Name,
            HeadBoneIndex = groom.HeadBoneIndex,
            Vertices = vertices.ToArray(),
            Indices = indices.ToArray(),
            Lods = meshLods,
            Bounds = new BoundingBox(minBounds, maxBounds)
        };
    }

    private static void AccumulateClumpStats(
        AibouGroom groom,
        Dictionary<int, int> counts,
        Dictionary<int, Vector3> centroids)
    {
        foreach (GroomStrand s in groom.Strands)
        {
            Vector3 root = s.ControlPoints[0];
            counts[s.ClumpId] = counts.TryGetValue(s.ClumpId, out int c) ? c + 1 : 1;
            centroids[s.ClumpId] = centroids.TryGetValue(s.ClumpId, out Vector3 sum) ? sum + root : root;
        }
        foreach (GroomCard card in groom.Cards)
        {
            Vector3 root = card.CenterLine[0];
            counts[card.ClumpId] = counts.TryGetValue(card.ClumpId, out int c) ? c + 1 : 1;
            centroids[card.ClumpId] = centroids.TryGetValue(card.ClumpId, out Vector3 sum) ? sum + root : root;
        }
        foreach (int key in counts.Keys)
        {
            centroids[key] /= Math.Max(counts[key], 1);
        }
    }

    private static void EmitStrands(
        AibouGroom groom,
        GroomLodLevel lod,
        Dictionary<int, int> clumpCounts,
        Dictionary<int, Vector3> clumpCentroids,
        List<AibouVertex> vertices,
        List<uint> indices,
        ref Vector3 minBounds,
        ref Vector3 maxBounds)
    {
        int totalStrands = groom.Strands.Length;
        int stride = Math.Max(1, (int)MathF.Round(1f / Math.Clamp(lod.StrandKeepRatio, 0.05f, 1f)));
        float widthScale = lod.WidthScale > 0f ? lod.WidthScale : MathF.Sqrt(stride);

        for (int sIdx = 0; sIdx < totalStrands; sIdx += stride)
        {
            GroomStrand strand = groom.Strands[sIdx];
            Vector3[] pts = strand.ControlPoints;
            int segments = Math.Min(Math.Max(pts.Length - 1, 1), lod.MaxSegmentsPerStrand);
            int pointCount = segments + 1;
            Vector3 clumpCenter = clumpCentroids.TryGetValue(strand.ClumpId, out Vector3 cc) ? cc : pts[0];
            int clumpCount = clumpCounts.TryGetValue(strand.ClumpId, out int cnt) ? cnt : 1;

            uint baseVertex = (uint)vertices.Count;
            for (int p = 0; p < pointCount; p++)
            {
                float vCoord = (float)p / segments;
                Vector3 pos = SamplePolyline(pts, vCoord);
                Vector3 prevPos = SamplePolyline(pts, MathF.Max(0f, vCoord - 0.05f));
                Vector3 nextPos = SamplePolyline(pts, MathF.Min(1f, vCoord + 0.05f));
                Vector3 tangent = NormalizeOrFallback(nextPos - prevPos, -Vector3.UnitY);

                // Orient ribbon normal outward from the clump centroid so lighting and silhouette stay volumetric.
                Vector3 radial = pos - clumpCenter;
                Vector3 normal = radial - tangent * Vector3.Dot(radial, tangent);
                normal = NormalizeOrFallback(normal, ComputePerpendicular(tangent));
                Vector3 side = NormalizeOrFallback(Vector3.Cross(normal, tangent), ComputePerpendicular(tangent));

                float halfWidth = 0.5f * Lerp(strand.RootWidth, strand.TipWidth, vCoord) * widthScale;
                float selfShadow = ComputeSelfShadow(
                    groom.SelfShadowDensity, strand.SelfShadowOpacity, clumpCount, radial.Length(), vCoord);
                Vector4 vertColor = new(selfShadow, selfShadow, selfShadow, 1f);

                Vector3 leftPos = pos - side * halfWidth;
                Vector3 rightPos = pos + side * halfWidth;
                ExpandBounds(leftPos, ref minBounds, ref maxBounds);
                ExpandBounds(rightPos, ref minBounds, ref maxBounds);

                vertices.Add(CreateGroomVertex(leftPos, normal, tangent, new Vector2(0f, vCoord), strand.BoneIndex, vertColor));
                vertices.Add(CreateGroomVertex(rightPos, normal, tangent, new Vector2(1f, vCoord), strand.BoneIndex, vertColor));

                if (p < segments)
                {
                    uint row0 = baseVertex + (uint)(p * 2);
                    uint row1 = row0 + 2;
                    indices.Add(row0);
                    indices.Add(row0 + 1);
                    indices.Add(row1 + 1);
                    indices.Add(row0);
                    indices.Add(row1 + 1);
                    indices.Add(row1);
                }
            }
        }
    }

    private static void EmitCards(
        AibouGroom groom,
        GroomLodLevel lod,
        Dictionary<int, int> clumpCounts,
        Dictionary<int, Vector3> clumpCentroids,
        List<AibouVertex> vertices,
        List<uint> indices,
        ref Vector3 minBounds,
        ref Vector3 maxBounds)
    {
        int stride = Math.Max(1, (int)MathF.Round(1f / Math.Clamp(lod.StrandKeepRatio, 0.05f, 1f)));
        float widthScale = lod.WidthScale > 0f ? lod.WidthScale : 1f;

        for (int cIdx = 0; cIdx < groom.Cards.Length; cIdx += stride)
        {
            GroomCard card = groom.Cards[cIdx];
            Vector3[] pts = card.CenterLine;
            int segments = Math.Min(Math.Max(pts.Length - 1, 1), lod.MaxSegmentsPerStrand);
            int pointCount = segments + 1;
            Vector3 clumpCenter = clumpCentroids.TryGetValue(card.ClumpId, out Vector3 cc) ? cc : pts[0];
            int clumpCount = clumpCounts.TryGetValue(card.ClumpId, out int cnt) ? cnt : 1;

            uint baseVertex = (uint)vertices.Count;
            for (int p = 0; p < pointCount; p++)
            {
                float vCoord = (float)p / segments;
                Vector3 pos = SamplePolyline(pts, vCoord);
                Vector3 prevPos = SamplePolyline(pts, MathF.Max(0f, vCoord - 0.05f));
                Vector3 nextPos = SamplePolyline(pts, MathF.Min(1f, vCoord + 0.05f));
                Vector3 tangent = NormalizeOrFallback(nextPos - prevPos, -Vector3.UnitY);

                Vector3 normal;
                if (card.Normals.Length == pts.Length)
                {
                    normal = NormalizeOrFallback(SamplePolyline(card.Normals, vCoord), Vector3.UnitZ);
                }
                else
                {
                    Vector3 radial = pos - clumpCenter;
                    normal = NormalizeOrFallback(radial - tangent * Vector3.Dot(radial, tangent), ComputePerpendicular(tangent));
                }

                Vector3 side = NormalizeOrFallback(Vector3.Cross(normal, tangent), ComputePerpendicular(tangent));
                float taper = 1f - 0.35f * vCoord * vCoord;
                float halfWidth = card.HalfWidth * taper * widthScale;
                float selfShadow = ComputeSelfShadow(
                    groom.SelfShadowDensity, card.SelfShadowOpacity, clumpCount, (pos - clumpCenter).Length(), vCoord);
                Vector4 vertColor = new(selfShadow, selfShadow, selfShadow, 1f);

                Vector3 leftPos = pos - side * halfWidth;
                Vector3 rightPos = pos + side * halfWidth;
                ExpandBounds(leftPos, ref minBounds, ref maxBounds);
                ExpandBounds(rightPos, ref minBounds, ref maxBounds);

                vertices.Add(CreateGroomVertex(leftPos, normal, tangent, new Vector2(0f, vCoord), card.BoneIndex, vertColor));
                vertices.Add(CreateGroomVertex(rightPos, normal, tangent, new Vector2(1f, vCoord), card.BoneIndex, vertColor));

                if (p < segments)
                {
                    uint row0 = baseVertex + (uint)(p * 2);
                    uint row1 = row0 + 2;
                    indices.Add(row0);
                    indices.Add(row0 + 1);
                    indices.Add(row1 + 1);
                    indices.Add(row0);
                    indices.Add(row1 + 1);
                    indices.Add(row1);
                }
            }
        }
    }

    private static float ComputeSelfShadow(
        float globalDensity,
        float localOpacity,
        int clumpCount,
        float radialDistance,
        float rootToTip)
    {
        // Deeper interior roots inside denser clumps attenuate more than outer tips.
        float densityFactor = MathF.Log2(1f + clumpCount) * 0.25f;
        float depthWeight = (1f - rootToTip * 0.65f) * MathF.Exp(-radialDistance * 8f);
        float opticalDepth = globalDensity * localOpacity * (0.35f + densityFactor) * (0.45f + depthWeight);
        return Math.Clamp(MathF.Exp(-opticalDepth), MinSelfShadowTransmittance, 1f);
    }

    private static AibouVertex CreateGroomVertex(
        Vector3 position,
        Vector3 normal,
        Vector3 tangent,
        Vector2 uv,
        uint boneIndex,
        Vector4 color) => new()
    {
        Position = position,
        Normal = normal,
        TexCoord = uv,
        Tangent = new Vector4(tangent, 1f),
        BoneIndex0 = boneIndex,
        BoneWeights = new Vector4(1f, 0f, 0f, 0f),
        Color = color
    };

    private static Vector3 SamplePolyline(Vector3[] points, float t)
    {
        if (points.Length == 1 || t <= 0f)
        {
            return points[0];
        }
        if (t >= 1f)
        {
            return points[^1];
        }

        float scaled = t * (points.Length - 1);
        int idx = Math.Clamp((int)MathF.Floor(scaled), 0, points.Length - 2);
        float frac = scaled - idx;
        return Vector3.Lerp(points[idx], points[idx + 1], frac);
    }

    private static Vector3 NormalizeOrFallback(Vector3 v, Vector3 fallback)
    {
        float lenSq = v.LengthSquared();
        return lenSq > 1e-10f ? v / MathF.Sqrt(lenSq) : fallback;
    }

    private static Vector3 ComputePerpendicular(Vector3 v)
    {
        Vector3 axis = MathF.Abs(v.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
        return NormalizeOrFallback(Vector3.Cross(axis, v), Vector3.UnitZ);
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private static void ExpandBounds(Vector3 p, ref Vector3 min, ref Vector3 max)
    {
        min = Vector3.Min(min, p);
        max = Vector3.Max(max, p);
    }
}
