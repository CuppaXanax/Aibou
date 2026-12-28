using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Rendering.VirtualGeometry;

/// <summary>
/// Virtualized geometry Visibility Buffer shaders: clear, compute software rasterizer, hardware rasterizer, and fullscreen
/// material-aware resolve (HLSL SM 6.6 only; packs depth and payload into 64-bit atomics).
/// </summary>
[AibouShader(Name = "AibouVisBuffer", RequiredFeatures = ShaderFeature.Int64 | ShaderFeature.BindlessResources)]
[ShaderProgram("Clear", ShaderProgramKind.Compute, nameof(ClearVisCS))]
[ShaderProgram("HardwareRaster", ShaderProgramKind.Graphics, nameof(HwVisVS), nameof(HwVisPS))]
[ShaderProgram("SoftwareRaster", ShaderProgramKind.Compute, nameof(DagSwRasterCS))]
[ShaderProgram("Resolve", ShaderProgramKind.Graphics, nameof(ResolveVS), nameof(ResolvePS))]
internal static partial class VisBufferShader
{
    [ShaderBinding(0, 0)]
    private static GpuStructuredBuffer<ClusterNode> Clusters;

    [ShaderBinding(1, 0, BindlessIndexField = "Constants.VisibleClustersBindlessIdx")]
    private static GpuStructuredBuffer<uint> VisibleClusters;

    [ShaderBinding(1, 1, BindlessIndexField = "Constants.IndicesBindlessIdx")]
    private static GpuStructuredBuffer<uint> Indices;

    [ShaderBinding(1, 2, BindlessIndexField = "Constants.VertexPositionsBindlessIdx")]
    private static GpuStructuredBuffer<uint> VertexPositions;

    [ShaderBinding(1, 3, BindlessIndexField = "Constants.VertexNormalsBindlessIdx")]
    private static GpuStructuredBuffer<uint> VertexNormals;

    [ShaderBinding(1, 4, BindlessIndexField = "Constants.VertexColorsBindlessIdx")]
    private static GpuStructuredBuffer<uint> VertexColors;

    [ShaderBinding(2, 0)]
    private static GpuRwStructuredBuffer<ulong> VisBufferUav;

    [ShaderBinding(2, 1)]
    private static GpuRwStructuredBuffer<uint> IndirectArgsUav;

    [ShaderBinding(0, 1)]
    private static GpuStructuredBuffer<UInt2> VisBufferSrv;

    [ConstantBuffer]
    [ShaderBinding(3, 1)]
    private static VisibilityConstants Constants;

    private static Float3 LoadVec3(GpuStructuredBuffer<uint> buf, uint vertexIdx)
    {
        uint b = vertexIdx * 4u;
        return new Float3(ShaderMath.AsFloat(buf[b + 0u]), ShaderMath.AsFloat(buf[b + 1u]), ShaderMath.AsFloat(buf[b + 2u]));
    }

    private static Float4 LoadColor(uint vertexIdx)
    {
        uint b = vertexIdx * 4u;
        return new Float4(
            ShaderMath.AsFloat(VertexColors[b + 0u]),
            ShaderMath.AsFloat(VertexColors[b + 1u]),
            ShaderMath.AsFloat(VertexColors[b + 2u]),
            ShaderMath.AsFloat(VertexColors[b + 3u]));
    }

    private static float EdgeFn(Float2 a, Float2 b, Float2 c)
    {
        return (c.x - a.x) * (b.y - a.y) - (c.y - a.y) * (b.x - a.x);
    }

    private static Float2 ToScreen(Float3 ndc)
    {
        return new Float2((ndc.x * 0.5f + 0.5f) * Constants.ViewportWidth, (0.5f - ndc.y * 0.5f) * Constants.ViewportHeight);
    }

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(8, 8, 1)]
    public static void ClearVisCS([SvDispatchThreadId] UInt3 dtid)
    {
        if (dtid.x == 0u && dtid.y == 0u)
        {
            // SW DispatchIndirect args (offset 0).
            IndirectArgsUav[0] = 0u;
            IndirectArgsUav[1] = 1u;
            IndirectArgsUav[2] = 1u;
            IndirectArgsUav[3] = 0u;

            // HW DrawIndirect args (offset 16): 124*3 = 372 verts per cluster instance.
            IndirectArgsUav[4] = 372u;
            IndirectArgsUav[5] = 0u;
            IndirectArgsUav[6] = 0u;
            IndirectArgsUav[7] = 0u;
        }

        if (dtid.x >= Constants.ViewportWidth || dtid.y >= Constants.ViewportHeight)
        {
            return;
        }

        VisBufferUav[dtid.y * Constants.ViewportWidth + dtid.x] = 0ul;
    }

    [ShaderEntry(ShaderStageKind.Vertex)]
    public static HwVisOut HwVisVS([SvVertexId] uint vid, [SvInstanceId] uint iid)
    {
        HwVisOut o;
        uint clusterIdx = VisibleClusters[Constants.ClusterCount + iid];
        ClusterNode c = Clusters[clusterIdx];
        uint triIdx = vid / 3u;
        if (triIdx >= c.TriangleCount)
        {
            o.Pos = new Float4(0.0f, 0.0f, -2.0f, 1.0f);
            o.Payload = 0u;
            return o;
        }

        uint vIdx = Indices[c.IndexOffset + vid];
        Float3 p = LoadVec3(VertexPositions, vIdx);
        o.Pos = ShaderMath.Mul(new Float4(p, 1.0f), Constants.ViewProj);
        o.Payload = 0x80000000u | ((clusterIdx + 1u) << 7) | (triIdx & 0x7Fu);
        return o;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    public static void HwVisPS(HwVisOut input)
    {
        if (input.Payload == 0u)
        {
            return;
        }

        uint px = (uint)input.Pos.x;
        uint py = (uint)input.Pos.y;
        if (px >= Constants.ViewportWidth || py >= Constants.ViewportHeight)
        {
            return;
        }

        uint invDepthBits = ShaderMath.AsUInt(1.0f - ShaderMath.Saturate(input.Pos.z));
        ulong packed = ((ulong)invDepthBits << 32) | input.Payload;
        GpuInterlocked.Max(ref VisBufferUav[py * Constants.ViewportWidth + px], packed);
    }

    [ShaderEntry(ShaderStageKind.Compute)]
    [NumThreads(64, 1, 1)]
    public static void DagSwRasterCS([SvGroupId] UInt3 groupId, [SvGroupThreadId] UInt3 localId)
    {
        uint clusterIdx = VisibleClusters[groupId.x];
        if (clusterIdx >= Constants.ClusterCount)
        {
            return;
        }

        ClusterNode c = Clusters[clusterIdx];

        // Each thread in the group rasterizes up to 2 triangles of this visible cluster.
        for (uint t = localId.x; t < c.TriangleCount; t += 64u)
        {
            uint baseIdx = c.IndexOffset + t * 3u;
            Float3 p0 = LoadVec3(VertexPositions, Indices[baseIdx + 0u]);
            Float3 p1 = LoadVec3(VertexPositions, Indices[baseIdx + 1u]);
            Float3 p2 = LoadVec3(VertexPositions, Indices[baseIdx + 2u]);

            Float4 c0 = ShaderMath.Mul(new Float4(p0, 1.0f), Constants.ViewProj);
            Float4 c1 = ShaderMath.Mul(new Float4(p1, 1.0f), Constants.ViewProj);
            Float4 c2 = ShaderMath.Mul(new Float4(p2, 1.0f), Constants.ViewProj);
            if (c0.w <= 0.05f || c1.w <= 0.05f || c2.w <= 0.05f)
            {
                continue;
            }

            Float3 ndc0 = c0.xyz / c0.w;
            Float3 ndc1 = c1.xyz / c1.w;
            Float3 ndc2 = c2.xyz / c2.w;

            Float2 s0 = ToScreen(ndc0);
            Float2 s1 = ToScreen(ndc1);
            Float2 s2 = ToScreen(ndc2);

            float area = EdgeFn(s0, s1, s2);
            if (ShaderMath.Abs(area) < 1e-4f)
            {
                continue;
            }

            if (area < 0.0f)
            {
                Float2 tmp = s1;
                s1 = s2;
                s2 = tmp;
                float td = ndc1.z;
                ndc1.z = ndc2.z;
                ndc2.z = td;
                area = -area;
            }

            int minX = ShaderMath.Max(0, (int)ShaderMath.Floor(ShaderMath.Min(s0.x, ShaderMath.Min(s1.x, s2.x))));
            int maxX = ShaderMath.Min((int)Constants.ViewportWidth - 1, (int)ShaderMath.Ceil(ShaderMath.Max(s0.x, ShaderMath.Max(s1.x, s2.x))));
            int minY = ShaderMath.Max(0, (int)ShaderMath.Floor(ShaderMath.Min(s0.y, ShaderMath.Min(s1.y, s2.y))));
            int maxY = ShaderMath.Min((int)Constants.ViewportHeight - 1, (int)ShaderMath.Ceil(ShaderMath.Max(s0.y, ShaderMath.Max(s1.y, s2.y))));

            // Guard extreme clipped triangles in the SW rasterizer.
            if ((maxX - minX) > 512 || (maxY - minY) > 512)
            {
                continue;
            }

            uint payload = ((clusterIdx + 1u) << 7) | (t & 0x7Fu);
            float invArea = 1.0f / area;
            for (int py = minY; py <= maxY; py++)
            {
                for (int px = minX; px <= maxX; px++)
                {
                    Float2 p = new Float2(px + 0.5f, py + 0.5f);
                    float w0 = EdgeFn(s1, s2, p);
                    float w1 = EdgeFn(s2, s0, p);
                    float w2 = EdgeFn(s0, s1, p);
                    if (w0 >= 0.0f && w1 >= 0.0f && w2 >= 0.0f)
                    {
                        float depth = ShaderMath.Saturate((w0 * ndc0.z + w1 * ndc1.z + w2 * ndc2.z) * invArea);
                        uint invDepthBits = ShaderMath.AsUInt(1.0f - depth);
                        ulong packed = ((ulong)invDepthBits << 32) | payload;
                        GpuInterlocked.Max(ref VisBufferUav[(uint)py * Constants.ViewportWidth + (uint)px], packed);
                    }
                }
            }
        }
    }

    [ShaderEntry(ShaderStageKind.Vertex)]
    public static VSOut ResolveVS([SvVertexId] uint vid)
    {
        VSOut o;
        Float2 uv = new Float2((vid << 1) & 2u, vid & 2u);
        o.Pos = new Float4(uv * new Float2(2.0f, -2.0f) + new Float2(-1.0f, 1.0f), 0.0f, 1.0f);
        o.UV = uv;
        return o;
    }

    [ShaderEntry(ShaderStageKind.Pixel)]
    [return: SvTarget]
    public static Float4 ResolvePS(VSOut input)
    {
        uint px = ShaderMath.Min((uint)(input.UV.x * Constants.ViewportWidth), Constants.ViewportWidth - 1u);
        uint py = ShaderMath.Min((uint)(input.UV.y * Constants.ViewportHeight), Constants.ViewportHeight - 1u);
        UInt2 packed = VisBufferSrv[py * Constants.ViewportWidth + px];
        uint payload = packed.x;
        if ((payload & 0x7FFFFFFFu) == 0u)
        {
            return new Float4(0.08f, 0.12f, 0.20f, 1.0f);
        }

        bool isHwRaster = (payload & 0x80000000u) != 0u;
        uint clusterIdx = ((payload >> 7) & 0xFFFFFFu) - 1u;
        uint triIdx = payload & 0x7Fu;

        if (Constants.DebugMode == 1u)
        {
            uint cid = clusterIdx + 1u;
            float depthShade = ShaderMath.Saturate(ShaderMath.AsFloat(packed.y)) * 0.65f + 0.35f;
            Float3 col = new Float3(
                ShaderMath.Frac(cid * 0.3183099f),
                ShaderMath.Frac(cid * 0.6180339f),
                ShaderMath.Frac(cid * 0.1913417f)) * 0.75f + 0.25f;
            return new Float4(col * depthShade, 1.0f);
        }

        // Material-aware Visibility Buffer shading: reconstruct triangle, analytic barycentrics, & smooth PBR normal.
        ClusterNode c = Clusters[clusterIdx];
        uint baseIdx = c.IndexOffset + triIdx * 3u;
        uint i0 = Indices[baseIdx + 0u];
        uint i1 = Indices[baseIdx + 1u];
        uint i2 = Indices[baseIdx + 2u];

        Float3 p0 = LoadVec3(VertexPositions, i0);
        Float3 p1 = LoadVec3(VertexPositions, i1);
        Float3 p2 = LoadVec3(VertexPositions, i2);

        Float4 c0 = ShaderMath.Mul(new Float4(p0, 1.0f), Constants.ViewProj);
        Float4 c1 = ShaderMath.Mul(new Float4(p1, 1.0f), Constants.ViewProj);
        Float4 c2 = ShaderMath.Mul(new Float4(p2, 1.0f), Constants.ViewProj);

        Float2 s0 = ToScreen(c0.xyz / c0.w);
        Float2 s1 = ToScreen(c1.xyz / c1.w);
        Float2 s2 = ToScreen(c2.xyz / c2.w);

        Float2 p = new Float2(px + 0.5f, py + 0.5f);
        float area = EdgeFn(s0, s1, s2);
        float w0 = 0.3333f;
        float w1 = 0.3333f;
        float w2 = 0.3334f;
        if (ShaderMath.Abs(area) > 1e-5f)
        {
            float invA = 1.0f / area;
            float sw0 = ShaderMath.Saturate(EdgeFn(s1, s2, p) * invA);
            float sw1 = ShaderMath.Saturate(EdgeFn(s2, s0, p) * invA);
            float sw2 = ShaderMath.Saturate(1.0f - sw0 - sw1);
            float pw0 = sw0 / c0.w;
            float pw1 = sw1 / c1.w;
            float pw2 = sw2 / c2.w;
            float invSum = 1.0f / ShaderMath.Max(1e-7f, pw0 + pw1 + pw2);
            w0 = pw0 * invSum;
            w1 = pw1 * invSum;
            w2 = pw2 * invSum;
        }

        Float3 n0 = LoadVec3(VertexNormals, i0);
        Float3 n1 = LoadVec3(VertexNormals, i1);
        Float3 n2 = LoadVec3(VertexNormals, i2);
        Float3 n = ShaderMath.Normalize(n0 * w0 + n1 * w1 + n2 * w2 + new Float3(0.0f, 1e-5f, 0.0f));
        Float3 worldPos = p0 * w0 + p1 * w1 + p2 * w2;

        // Physically inspired directional + hemisphere shading.
        Float3 l = ShaderMath.Normalize(new Float3(0.55f, 0.78f, 0.30f));
        Float3 v = ShaderMath.Normalize(Constants.CameraPos.xyz - worldPos);
        Float3 h = ShaderMath.Normalize(l + v);
        float ndl = ShaderMath.Saturate(ShaderMath.Dot(n, l));

        if (Constants.DebugMode == 2u)
        {
            // HW vs SW rasterizer split visualization: green = SW compute, orange = HW graphics.
            Float3 tint = isHwRaster ? new Float3(0.96f, 0.44f, 0.12f) : new Float3(0.16f, 0.86f, 0.36f);
            return new Float4(tint * (0.35f + 0.65f * ndl), 1.0f);
        }

        float spec = ShaderMath.Pow(ShaderMath.Saturate(ShaderMath.Dot(n, h)), 32.0f) * 0.28f;
        Float3 hemi = ShaderMath.Lerp(new Float3(0.14f, 0.16f, 0.20f), new Float3(0.32f, 0.40f, 0.52f), n.y * 0.5f + 0.5f);
        Float4 vertexColor = LoadColor(i0) * w0 + LoadColor(i1) * w1 + LoadColor(i2) * w2;
        Float3 albedo = vertexColor.xyz;
        Float3 litColor = albedo * (hemi + new Float3(1.15f, 1.10f, 1.02f) * ndl) + new Float3(spec, spec, spec);
        return new Float4(ShaderMath.Saturate(litColor.x), ShaderMath.Saturate(litColor.y), ShaderMath.Saturate(litColor.z), vertexColor.w);
    }

    /// <summary>GPU DAG cluster node (64 bytes, mirrors <c>VirtualClusterNode</c>).</summary>
    internal struct ClusterNode
    {
        public Float3 BoundsCenter;
        public float BoundsRadius;
        public Float3 ConeAxis;
        public float ConeCutoff;
        public uint IndexOffset;
        public uint TriangleCount;
        public float SelfError;
        public float ParentError;
        public uint LodLevel;
        public uint GroupId;
        public uint MaterialSlot;
        public uint Reserved;
    }

    /// <summary>Hardware rasterizer varyings: clip position and flat packed cluster/triangle payload.</summary>
    internal struct HwVisOut
    {
        [SvPosition]
        public Float4 Pos;

        public uint Payload;
    }

    /// <summary>Fullscreen resolve varyings.</summary>
    internal struct VSOut
    {
        [SvPosition]
        public Float4 Pos;

        public Float2 UV;
    }
}
