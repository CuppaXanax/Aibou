using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Content.VirtualGeometry;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;

namespace Aibou.Rendering.VirtualGeometry;

/// <summary>
/// Implements a GPU-driven virtualized geometry pass executing per-cluster DAG LOD-cut selection, compute software rasterization into a packed atomic Visibility Buffer, and fullscreen cluster-shaded resolve.
/// </summary>
public sealed class VirtualizedGeometryPass : IRenderPass, IDisposable
{
    private const string DagCullHlsl = """
    struct ClusterNode
    {
        float3 BoundsCenter;
        float  BoundsRadius;
        float3 ParentBoundsCenter;
        float  ParentBoundsRadius;
        uint   IndexOffset;
        uint   TriangleCount;
        float  SelfError;
        float  ParentError;
        uint   LodLevel;
        uint   GroupId;
        uint   MaterialSlot;
        uint   Reserved;
    };

    cbuffer VisCB : register(b1, space0)
    {
        float4x4 ViewProj;
        float4   CameraPos;
        uint     ViewportWidth;
        uint     ViewportHeight;
        uint     ClusterCount;
        uint     IndicesBindlessIdx;
        float    ErrorThresholdPixels;
        uint     VisibleClustersBindlessIdx;
        float    ProjScaleY;
        uint     VertexNormalsBindlessIdx;
        uint     ClustersBindlessIdx;
        uint     VertexPositionsBindlessIdx;
        uint     DebugMode;
        float    FrustumScaleX;
        float    FrustumScaleY;
        float    HwRasterThresholdPx;
        uint     PageFlagsBindlessIdx;
        uint     UsePageStreaming;
    };

    StructuredBuffer<ClusterNode> Clusters           : register(t0, space0);
    StructuredBuffer<uint>        BindlessUints[]    : register(t0, space1);
    RWStructuredBuffer<uint>      VisibleClustersUav : register(u0, space0);
    RWStructuredBuffer<uint>      IndirectArgsUav    : register(u1, space0);

    float ProjectedPixelError(float3 center, float radius, float worldError)
    {
        float dist = max(0.25, length(CameraPos.xyz - center) - radius);
        return (worldError * ProjScaleY) / dist;
    }

    [numthreads(64, 1, 1)]
    void DagCullCS(uint3 dtid : SV_DispatchThreadID)
    {
        uint clusterIdx = dtid.x;
        if (clusterIdx >= ClusterCount) return;

        ClusterNode c = Clusters[clusterIdx];

        // 0. Page residency check & coarse-parent fallback when geometry streaming is enabled
        bool allChildrenResident = true;
        if (UsePageStreaming != 0u)
        {
            StructuredBuffer<uint> pageFlags = BindlessUints[NonUniformResourceIndex(PageFlagsBindlessIdx)];
            uint flags = pageFlags[c.Reserved];
            if ((flags & 1u) == 0u) return; // Page not resident
            allChildrenResident = (flags & 2u) != 0u;
        }

        // 1. Monotonic shared-group screen-space pixel-error DAG cut (with coarse-parent streaming fallback)
        float selfPx   = ProjectedPixelError(c.BoundsCenter, c.BoundsRadius, c.SelfError);
        float parentPx = c.ParentError >= 1e30 ? 1e30 : ProjectedPixelError(c.ParentBoundsCenter, c.ParentBoundsRadius, c.ParentError);
        bool cutAccept = (selfPx <= ErrorThresholdPixels) || (UsePageStreaming != 0u && !allChildrenResident);
        if (!(cutAccept && parentPx > ErrorThresholdPixels))
            return;

        // 2. Exact clip-space frustum sphere cull using sqrt(Pii^2 + 1) per-axis margins
        float4 clipCenter = mul(float4(c.BoundsCenter, 1.0), ViewProj);
        if (clipCenter.w < -c.BoundsRadius) return;
        if (abs(clipCenter.x) > clipCenter.w + c.BoundsRadius * FrustumScaleX) return;
        if (abs(clipCenter.y) > clipCenter.w + c.BoundsRadius * FrustumScaleY) return;

        // 3. Hybrid HW / SW rasterizer routing based on projected average triangle edge length (pixels)
        float dist = max(0.25, length(CameraPos.xyz - c.BoundsCenter) - c.BoundsRadius);
        float projDiamPx = (2.0 * c.BoundsRadius * ProjScaleY) / dist;
        float avgTriEdgePx = projDiamPx / max(1.0, sqrt((float)c.TriangleCount));
        bool nearCamera = clipCenter.w < (c.BoundsRadius * 1.5);
        bool useHw = (HwRasterThresholdPx < 1e7) && (nearCamera || avgTriEdgePx >= HwRasterThresholdPx);

        if (useHw)
        {
            uint hwSlot;
            InterlockedAdd(IndirectArgsUav[5], 1u, hwSlot);
            if (hwSlot < ClusterCount)
            {
                VisibleClustersUav[ClusterCount + hwSlot] = clusterIdx;
            }
        }
        else
        {
            uint slot;
            InterlockedAdd(IndirectArgsUav[0], 1u, slot);
            if (slot < 65535u)
            {
                VisibleClustersUav[slot] = clusterIdx;
            }
            else
            {
                InterlockedMin(IndirectArgsUav[0], 65535u);
            }
        }
    }
    """;

    private const string VisBufferHlsl = """
    struct ClusterNode
    {
        float3 BoundsCenter;
        float  BoundsRadius;
        float3 ConeAxis;
        float  ConeCutoff;
        uint   IndexOffset;
        uint   TriangleCount;
        float  SelfError;
        float  ParentError;
        uint   LodLevel;
        uint   GroupId;
        uint   MaterialSlot;
        uint   Reserved;
    };

    cbuffer VisCB : register(b1, space0)
    {
        float4x4 ViewProj;
        float4   CameraPos;
        uint     ViewportWidth;
        uint     ViewportHeight;
        uint     ClusterCount;
        uint     IndicesBindlessIdx;
        float    ErrorThresholdPixels;
        uint     VisibleClustersBindlessIdx;
        float    ProjScaleY;
        uint     VertexNormalsBindlessIdx;
        uint     ClustersBindlessIdx;
        uint     VertexPositionsBindlessIdx;
        uint     DebugMode;
        float    FrustumScaleX;
        float    FrustumScaleY;
        float    HwRasterThresholdPx;
        uint     PageFlagsBindlessIdx;
        uint     UsePageStreaming;
    };

    StructuredBuffer<ClusterNode> Clusters        : register(t0, space0);
    StructuredBuffer<uint>        BindlessUints[] : register(t0, space1);
    RWStructuredBuffer<uint64_t>  VisBufferUav    : register(u0, space0);
    RWStructuredBuffer<uint>      IndirectArgsUav : register(u1, space0);

    float3 LoadVec3(StructuredBuffer<uint> buf, uint vertexIdx)
    {
        uint b = vertexIdx * 4u;
        return float3(asfloat(buf[b + 0u]), asfloat(buf[b + 1u]), asfloat(buf[b + 2u]));
    }

    [numthreads(8, 8, 1)]
    void ClearVisCS(uint3 dtid : SV_DispatchThreadID)
    {
        if (dtid.x == 0 && dtid.y == 0)
        {
            // SW DispatchIndirect args (offset 0)
            IndirectArgsUav[0] = 0u;
            IndirectArgsUav[1] = 1u;
            IndirectArgsUav[2] = 1u;
            IndirectArgsUav[3] = 0u;
            // HW DrawIndirect args (offset 16): 124*3 = 372 verts per cluster instance
            IndirectArgsUav[4] = 372u;
            IndirectArgsUav[5] = 0u;
            IndirectArgsUav[6] = 0u;
            IndirectArgsUav[7] = 0u;
        }
        if (dtid.x >= ViewportWidth || dtid.y >= ViewportHeight) return;
        VisBufferUav[dtid.y * ViewportWidth + dtid.x] = (uint64_t)0;
    }

    struct HwVisOut
    {
        float4 Pos : SV_POSITION;
        nointerpolation uint Payload : TEXCOORD0;
    };

    HwVisOut HwVisVS(uint vid : SV_VertexID, uint iid : SV_InstanceID)
    {
        HwVisOut o;
        StructuredBuffer<uint> visibleClusters = BindlessUints[NonUniformResourceIndex(VisibleClustersBindlessIdx)];
        uint clusterIdx = visibleClusters[ClusterCount + iid];
        ClusterNode c = Clusters[clusterIdx];
        uint triIdx = vid / 3u;
        if (triIdx >= c.TriangleCount)
        {
            o.Pos = float4(0.0, 0.0, -2.0, 1.0);
            o.Payload = 0u;
            return o;
        }
        StructuredBuffer<uint> indices = BindlessUints[NonUniformResourceIndex(IndicesBindlessIdx)];
        StructuredBuffer<uint> positions = BindlessUints[NonUniformResourceIndex(VertexPositionsBindlessIdx)];
        uint vIdx = indices[c.IndexOffset + vid];
        float3 p = LoadVec3(positions, vIdx);
        o.Pos = mul(float4(p, 1.0), ViewProj);
        o.Payload = 0x80000000u | ((clusterIdx + 1u) << 7) | (triIdx & 0x7Fu);
        return o;
    }

    void HwVisPS(HwVisOut input)
    {
        if (input.Payload == 0u) return;
        uint px = (uint)input.Pos.x;
        uint py = (uint)input.Pos.y;
        if (px >= ViewportWidth || py >= ViewportHeight) return;
        uint invDepthBits = asuint(1.0 - saturate(input.Pos.z));
        uint64_t packed = ((uint64_t)invDepthBits << 32) | (uint64_t)input.Payload;
        InterlockedMax(VisBufferUav[py * ViewportWidth + px], packed);
    }

    float EdgeFn(float2 a, float2 b, float2 c)
    {
        return (c.x - a.x) * (b.y - a.y) - (c.y - a.y) * (b.x - a.x);
    }

    [numthreads(64, 1, 1)]
    void DagSwRasterCS(uint3 groupId : SV_GroupID, uint3 localId : SV_GroupThreadID)
    {
        StructuredBuffer<uint> visibleClusters = BindlessUints[NonUniformResourceIndex(VisibleClustersBindlessIdx)];
        uint clusterIdx = visibleClusters[groupId.x];
        if (clusterIdx >= ClusterCount) return;

        ClusterNode c = Clusters[clusterIdx];

        // Each thread in the group rasterizes up to 2 triangles of this visible cluster
        StructuredBuffer<uint> indices = BindlessUints[NonUniformResourceIndex(IndicesBindlessIdx)];
        StructuredBuffer<uint> positions = BindlessUints[NonUniformResourceIndex(VertexPositionsBindlessIdx)];
        for (uint t = localId.x; t < c.TriangleCount; t += 64)
        {
            uint baseIdx = c.IndexOffset + t * 3;
            float3 p0 = LoadVec3(positions, indices[baseIdx + 0]);
            float3 p1 = LoadVec3(positions, indices[baseIdx + 1]);
            float3 p2 = LoadVec3(positions, indices[baseIdx + 2]);

            float4 c0 = mul(float4(p0, 1.0), ViewProj);
            float4 c1 = mul(float4(p1, 1.0), ViewProj);
            float4 c2 = mul(float4(p2, 1.0), ViewProj);
            if (c0.w <= 0.05 || c1.w <= 0.05 || c2.w <= 0.05) continue;

            float3 ndc0 = c0.xyz / c0.w;
            float3 ndc1 = c1.xyz / c1.w;
            float3 ndc2 = c2.xyz / c2.w;

            float2 s0 = float2((ndc0.x * 0.5 + 0.5) * ViewportWidth, (0.5 - ndc0.y * 0.5) * ViewportHeight);
            float2 s1 = float2((ndc1.x * 0.5 + 0.5) * ViewportWidth, (0.5 - ndc1.y * 0.5) * ViewportHeight);
            float2 s2 = float2((ndc2.x * 0.5 + 0.5) * ViewportWidth, (0.5 - ndc2.y * 0.5) * ViewportHeight);

            float area = EdgeFn(s0, s1, s2);
            if (abs(area) < 1e-4) continue;
            if (area < 0.0)
            {
                float2 tmp = s1; s1 = s2; s2 = tmp;
                float td = ndc1.z; ndc1.z = ndc2.z; ndc2.z = td;
                area = -area;
            }

            int minX = max(0, (int)floor(min(s0.x, min(s1.x, s2.x))));
            int maxX = min((int)ViewportWidth - 1, (int)ceil(max(s0.x, max(s1.x, s2.x))));
            int minY = max(0, (int)floor(min(s0.y, min(s1.y, s2.y))));
            int maxY = min((int)ViewportHeight - 1, (int)ceil(max(s0.y, max(s1.y, s2.y))));

            // Guard extreme clipped triangles in SW rasterizer
            if ((maxX - minX) > 512 || (maxY - minY) > 512) continue;

            uint payload = ((clusterIdx + 1u) << 7) | (t & 0x7Fu);
            float invArea = 1.0 / area;
            for (int py = minY; py <= maxY; py++)
            {
                for (int px = minX; px <= maxX; px++)
                {
                    float2 p = float2(px + 0.5, py + 0.5);
                    float w0 = EdgeFn(s1, s2, p);
                    float w1 = EdgeFn(s2, s0, p);
                    float w2 = EdgeFn(s0, s1, p);
                    if (w0 >= 0.0 && w1 >= 0.0 && w2 >= 0.0)
                    {
                        float depth = saturate((w0 * ndc0.z + w1 * ndc1.z + w2 * ndc2.z) * invArea);
                        uint invDepthBits = asuint(1.0 - depth);
                        uint64_t packed = ((uint64_t)invDepthBits << 32) | (uint64_t)payload;
                        InterlockedMax(VisBufferUav[(uint)py * ViewportWidth + (uint)px], packed);
                    }
                }
            }
        }
    }

    struct VSOut { float4 Pos : SV_POSITION; float2 UV : TEXCOORD0; };

    VSOut ResolveVS(uint vid : SV_VertexID)
    {
        VSOut o;
        float2 uv = float2((vid << 1) & 2, vid & 2);
        o.Pos = float4(uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
        o.UV = uv;
        return o;
    }

    StructuredBuffer<uint2> VisBufferSrv : register(t1, space0);

    float4 ResolvePS(VSOut input) : SV_TARGET0
    {
        uint px = min((uint)(input.UV.x * ViewportWidth), ViewportWidth - 1);
        uint py = min((uint)(input.UV.y * ViewportHeight), ViewportHeight - 1);
        uint2 packed = VisBufferSrv[py * ViewportWidth + px];
        uint payload = packed.x;
        if ((payload & 0x7FFFFFFFu) == 0u) return float4(0.08, 0.12, 0.20, 1.0);

        bool isHwRaster = (payload & 0x80000000u) != 0u;
        uint clusterIdx = ((payload >> 7) & 0xFFFFFFu) - 1u;
        uint triIdx = payload & 0x7Fu;

        if (DebugMode == 1u)
        {
            uint cid = clusterIdx + 1u;
            float depthShade = saturate(asfloat(packed.y)) * 0.65 + 0.35;
            float3 col = float3(
                frac(cid * 0.3183099),
                frac(cid * 0.6180339),
                frac(cid * 0.1913417)) * 0.75 + 0.25;
            return float4(col * depthShade, 1.0);
        }

        // Material-aware Visibility Buffer shading: reconstruct triangle, analytic barycentrics, & smooth PBR normal
        StructuredBuffer<uint> indices = BindlessUints[NonUniformResourceIndex(IndicesBindlessIdx)];
        StructuredBuffer<uint> positions = BindlessUints[NonUniformResourceIndex(VertexPositionsBindlessIdx)];
        StructuredBuffer<uint> normals = BindlessUints[NonUniformResourceIndex(VertexNormalsBindlessIdx)];

        ClusterNode c = Clusters[clusterIdx];
        uint baseIdx = c.IndexOffset + triIdx * 3u;
        uint i0 = indices[baseIdx + 0u];
        uint i1 = indices[baseIdx + 1u];
        uint i2 = indices[baseIdx + 2u];

        float3 p0 = LoadVec3(positions, i0);
        float3 p1 = LoadVec3(positions, i1);
        float3 p2 = LoadVec3(positions, i2);

        float4 c0 = mul(float4(p0, 1.0), ViewProj);
        float4 c1 = mul(float4(p1, 1.0), ViewProj);
        float4 c2 = mul(float4(p2, 1.0), ViewProj);

        float2 s0 = float2((c0.x / c0.w * 0.5 + 0.5) * ViewportWidth, (0.5 - c0.y / c0.w * 0.5) * ViewportHeight);
        float2 s1 = float2((c1.x / c1.w * 0.5 + 0.5) * ViewportWidth, (0.5 - c1.y / c1.w * 0.5) * ViewportHeight);
        float2 s2 = float2((c2.x / c2.w * 0.5 + 0.5) * ViewportWidth, (0.5 - c2.y / c2.w * 0.5) * ViewportHeight);

        float2 p = float2(px + 0.5, py + 0.5);
        float area = EdgeFn(s0, s1, s2);
        float w0 = 0.3333, w1 = 0.3333, w2 = 0.3334;
        if (abs(area) > 1e-5)
        {
            float invA = 1.0 / area;
            float sw0 = saturate(EdgeFn(s1, s2, p) * invA);
            float sw1 = saturate(EdgeFn(s2, s0, p) * invA);
            float sw2 = saturate(1.0 - sw0 - sw1);
            float pw0 = sw0 / c0.w;
            float pw1 = sw1 / c1.w;
            float pw2 = sw2 / c2.w;
            float invSum = 1.0 / max(1e-7, pw0 + pw1 + pw2);
            w0 = pw0 * invSum;
            w1 = pw1 * invSum;
            w2 = pw2 * invSum;
        }

        float3 n0 = LoadVec3(normals, i0);
        float3 n1 = LoadVec3(normals, i1);
        float3 n2 = LoadVec3(normals, i2);
        float3 N = normalize(n0 * w0 + n1 * w1 + n2 * w2 + float3(0, 1e-5, 0));
        float3 worldPos = p0 * w0 + p1 * w1 + p2 * w2;

        // Physically inspired directional + hemisphere shading
        float3 L = normalize(float3(0.55, 0.78, 0.30));
        float3 V = normalize(CameraPos.xyz - worldPos);
        float3 H = normalize(L + V);
        float ndl = saturate(dot(N, L));

        if (DebugMode == 2u)
        {
            // HW vs SW Rasterizer split visualization: Green = SW Compute, Orange = HW Graphics
            float3 tint = isHwRaster ? float3(0.96, 0.44, 0.12) : float3(0.16, 0.86, 0.36);
            return float4(tint * (0.35 + 0.65 * ndl), 1.0);
        }

        float spec = pow(saturate(dot(N, H)), 32.0) * 0.28;
        float3 hemi = lerp(float3(0.14, 0.16, 0.20), float3(0.32, 0.40, 0.52), N.y * 0.5 + 0.5);
        float3 albedo = lerp(float3(0.35, 0.52, 0.38), float3(0.68, 0.64, 0.58), saturate(worldPos.y * 0.6 + 0.45));
        float3 color = albedo * (hemi + float3(1.15, 1.10, 1.02) * ndl) + float3(spec, spec, spec);
        return float4(saturate(color), 1.0);
    }
    """;

    private readonly uint _width;
    private readonly uint _height;
    private IRhiDevice? _device;
    private RenderGraphResourceId _backBuffer;

    private RhiPipelineHandle _clearPso;
    private RhiPipelineHandle _cullPso;
    private RhiPipelineHandle _rasterPso;
    private RhiPipelineHandle _hwRasterPso;
    private RhiPipelineHandle _resolvePso;

    private const int FrameSlots = 3;
    private RhiBufferHandle _clusterBuf;
    private RhiBufferHandle _vertexPosBuf;
    private RhiBufferHandle _vertexNormBuf;
    private RhiBufferHandle _indexBuf;
    private RhiBufferHandle _visBuf;
    private RhiBufferHandle _visibleClustersBuf;
    private RhiBufferHandle _indirectArgsBuf;
    private readonly RhiBufferHandle[] _cbs = new RhiBufferHandle[FrameSlots];
    private readonly RhiBufferHandle[] _pageFlagsBufs = new RhiBufferHandle[FrameSlots];
    private uint _clusterCount;

    private readonly RhiTextureHandle[] _rtScratch = new RhiTextureHandle[1];
    private readonly RhiResourceBarrier[] _barriers1 = new RhiResourceBarrier[1];
    private readonly RhiResourceBarrier[] _barriers2 = new RhiResourceBarrier[2];

    public string Name => "VirtualizedGeometryVisBufferPass";
    public RenderPassStage Stage => RenderPassStage.Geometry;
    public float ErrorThreshold { get; set; } = 1.5f;
    public float HwRasterThresholdPx { get; set; } = 8.0f;
    public uint VisualizationMode { get; set; }
    public bool DebugClusterColors
    {
        get => VisualizationMode == 1u;
        set => VisualizationMode = value ? 1u : 0u;
    }
    public VirtualGeometryPagePool? PagePool { get; private set; }

    public VirtualizedGeometryPass(uint width, uint height)
    {
        _width = width;
        _height = height;
    }

    public void Initialize(IRhiDevice device, IShaderCompiler compiler, VirtualGeometryMesh dagMesh, int maxResidentPages = 0)
    {
        _device = device;
        _clusterCount = (uint)dagMesh.Clusters.Length;

        if (maxResidentPages > 0)
        {
            var pageTable = VirtualGeometryPageTable.Build(dagMesh);
            PagePool = new VirtualGeometryPagePool(dagMesh, pageTable, maxResidentPages);
            ulong pageBufBytes = (ulong)System.Math.Max(1, pageTable.Pages.Length) * sizeof(uint);
            for (int i = 0; i < FrameSlots; i++)
            {
                _pageFlagsBufs[i] = device.CreateBuffer(new RhiBufferDesc(pageBufBytes, RhiBufferUsage.ShaderResource, RhiHeapType.Upload, 4));
                device.UploadBufferData<uint>(_pageFlagsBufs[i], PagePool.GpuPageFlags);
            }
        }

        var positions = new Vector4[dagMesh.Vertices.Length];
        var normals = new Vector4[dagMesh.Vertices.Length];
        for (int i = 0; i < dagMesh.Vertices.Length; i++)
        {
            positions[i] = new Vector4(dagMesh.Vertices[i].Position, 1f);
            normals[i] = new Vector4(dagMesh.Vertices[i].Normal, 0f);
        }

        _clusterBuf = device.CreateBuffer(new RhiBufferDesc((ulong)(dagMesh.Clusters.Length * 64), RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst, RhiHeapType.Default, 64));
        device.UploadBufferData<VirtualClusterNode>(_clusterBuf, dagMesh.Clusters);

        _vertexPosBuf = device.CreateBuffer(new RhiBufferDesc((ulong)(positions.Length * 16), RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst, RhiHeapType.Default, 4));
        device.UploadBufferData<Vector4>(_vertexPosBuf, positions);

        _vertexNormBuf = device.CreateBuffer(new RhiBufferDesc((ulong)(normals.Length * 16), RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst, RhiHeapType.Default, 4));
        device.UploadBufferData<Vector4>(_vertexNormBuf, normals);

        _indexBuf = device.CreateBuffer(new RhiBufferDesc((ulong)(dagMesh.Indices.Length * sizeof(uint)), RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst, RhiHeapType.Default, 4));
        device.UploadBufferData<uint>(_indexBuf, dagMesh.Indices);

        _visBuf = device.CreateBuffer(new RhiBufferDesc((ulong)_width * _height * sizeof(ulong), RhiBufferUsage.UnorderedAccess | RhiBufferUsage.ShaderResource, RhiHeapType.Default, 8));
        _visibleClustersBuf = device.CreateBuffer(new RhiBufferDesc((ulong)System.Math.Max(1u, _clusterCount) * 2UL * sizeof(uint), RhiBufferUsage.UnorderedAccess | RhiBufferUsage.ShaderResource, RhiHeapType.Default, 4));
        _indirectArgsBuf = device.CreateBuffer(new RhiBufferDesc(32, RhiBufferUsage.UnorderedAccess | RhiBufferUsage.IndirectArgument, RhiHeapType.Default, 4));
        for (int i = 0; i < FrameSlots; i++)
            _cbs[i] = device.CreateBuffer(new RhiBufferDesc(256, RhiBufferUsage.Constant, RhiHeapType.Upload));

        var clearCs = compiler.Compile(new ShaderCompileRequest("ClearVisCS", VisBufferHlsl, "ClearVisCS", ShaderStage.Compute, TargetProfile: "6_6"));
        var cullCs = compiler.Compile(new ShaderCompileRequest("DagCullCS", DagCullHlsl, "DagCullCS", ShaderStage.Compute, TargetProfile: "6_6"));
        var rasterCs = compiler.Compile(new ShaderCompileRequest("DagSwRasterCS", VisBufferHlsl, "DagSwRasterCS", ShaderStage.Compute, TargetProfile: "6_6"));
        var hwVs = compiler.Compile(new ShaderCompileRequest("HwVisVS", VisBufferHlsl, "HwVisVS", ShaderStage.Vertex, TargetProfile: "6_6"));
        var hwPs = compiler.Compile(new ShaderCompileRequest("HwVisPS", VisBufferHlsl, "HwVisPS", ShaderStage.Pixel, TargetProfile: "6_6"));
        var resVs = compiler.Compile(new ShaderCompileRequest("VisResolveVS", VisBufferHlsl, "ResolveVS", ShaderStage.Vertex, TargetProfile: "6_6"));
        var resPs = compiler.Compile(new ShaderCompileRequest("VisResolvePS", VisBufferHlsl, "ResolvePS", ShaderStage.Pixel, TargetProfile: "6_6"));

        _clearPso = device.CreateComputePipeline(new RhiComputePipelineDesc { ComputeShaderBytecode = clearCs.Bytecode });
        _cullPso = device.CreateComputePipeline(new RhiComputePipelineDesc { ComputeShaderBytecode = cullCs.Bytecode });
        _rasterPso = device.CreateComputePipeline(new RhiComputePipelineDesc { ComputeShaderBytecode = rasterCs.Bytecode });
        _hwRasterPso = device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = hwVs.Bytecode,
            PixelShaderBytecode = hwPs.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None
        });
        _resolvePso = device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = resVs.Bytecode,
            PixelShaderBytecode = resPs.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RhiFormat.R8G8B8A8_UNorm],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None
        });
    }

    public void Setup(RenderGraphBuilder builder)
    {
        _backBuffer = builder.FindTexture("BackBuffer");
        builder.UseTexture(_backBuffer, RhiResourceState.RenderTarget);
    }

    public void Execute(RenderGraphContext ctx)
    {
        if (_clusterCount == 0 || !_visBuf.IsValid) return;
        var cmd = ctx.CommandList;

        var proj = ctx.Scene.Camera.ProjectionMatrix;
        float p00 = System.MathF.Abs(proj.M11);
        float p11 = System.MathF.Abs(proj.M22);
        float projScaleY = p11 * _height * 0.5f;
        int frameSlot = (int)(ctx.FrameIndex % FrameSlots);
        var cbBuf = _cbs[frameSlot];
        uint pageFlagsBindlessIdx = 0u;
        uint useStreaming = 0u;

        if (PagePool is not null && _pageFlagsBufs[frameSlot].IsValid)
        {
            PagePool.UpdateStreaming(ctx.Scene.Camera.Position, ErrorThreshold, projScaleY);
            ctx.Device.UploadBufferData<uint>(_pageFlagsBufs[frameSlot], PagePool.GpuPageFlags);
            PagePool.MarkUploaded();
            pageFlagsBindlessIdx = ctx.Device.GetBindlessIndex(_pageFlagsBufs[frameSlot]).Index;
            useStreaming = 1u;
        }

        var cb = new VisBufferConstants
        {
            ViewProj = Matrix4x4.Transpose(ctx.Scene.Camera.ViewProjectionMatrix),
            CameraPos = new Vector4(ctx.Scene.Camera.Position, 1f),
            ViewportWidth = _width,
            ViewportHeight = _height,
            ClusterCount = _clusterCount,
            IndicesBindlessIdx = ctx.Device.GetBindlessIndex(_indexBuf).Index,
            ErrorThresholdPixels = ErrorThreshold,
            VisibleClustersBindlessIdx = ctx.Device.GetBindlessIndex(_visibleClustersBuf).Index,
            ProjScaleY = projScaleY,
            VertexNormalsBindlessIdx = ctx.Device.GetBindlessIndex(_vertexNormBuf).Index,
            ClustersBindlessIdx = ctx.Device.GetBindlessIndex(_clusterBuf).Index,
            VertexPositionsBindlessIdx = ctx.Device.GetBindlessIndex(_vertexPosBuf).Index,
            DebugMode = VisualizationMode,
            FrustumScaleX = System.MathF.Sqrt(p00 * p00 + 1f),
            FrustumScaleY = System.MathF.Sqrt(p11 * p11 + 1f),
            HwRasterThresholdPx = HwRasterThresholdPx,
            PageFlagsBindlessIdx = pageFlagsBindlessIdx,
            UsePageStreaming = useStreaming
        };
        ctx.Device.UploadBufferData(cbBuf, MemoryMarshal.CreateReadOnlySpan(ref cb, 1));

        // Note: D3D12 buffers implicitly decay to COMMON after ExecuteCommandLists and promote to UAV on first use.

        // 1. Clear Visibility Buffer & reset SW DispatchIndirect + HW DrawIndirect args
        cmd.SetPipeline(_clearPso);
        cmd.SetConstantBuffer(1, cbBuf);
        cmd.SetUnorderedAccessBuffer(5, _visBuf);
        cmd.SetUnorderedAccessBuffer(6, _indirectArgsBuf);
        cmd.Dispatch((_width + 7) / 8, (_height + 7) / 8, 1);

        // UAV barrier so IndirectArgs reset completes before DagCullCS atomic increments
        _barriers2[0] = RhiResourceBarrier.Transition(_visBuf, RhiResourceState.UnorderedAccess, RhiResourceState.UnorderedAccess);
        _barriers2[1] = RhiResourceBarrier.Transition(_indirectArgsBuf, RhiResourceState.UnorderedAccess, RhiResourceState.UnorderedAccess);
        cmd.ResourceBarrier(_barriers2);

        // 2. Compact GPU Cluster DAG LOD-cut + frustum cull + HW/SW split (1 thread per cluster)
        cmd.SetPipeline(_cullPso);
        cmd.SetConstantBuffer(1, cbBuf);
        cmd.SetShaderResourceBuffer(2, _clusterBuf);
        cmd.SetUnorderedAccessBuffer(5, _visibleClustersBuf);
        cmd.SetUnorderedAccessBuffer(6, _indirectArgsBuf);
        cmd.Dispatch((_clusterCount + 63) / 64, 1, 1);

        // Transition culled cluster lists & indirect args for SW DispatchIndirect + HW DrawIndirect
        _barriers2[0] = RhiResourceBarrier.Transition(_visibleClustersBuf, RhiResourceState.UnorderedAccess, RhiResourceState.ShaderResource);
        _barriers2[1] = RhiResourceBarrier.Transition(_indirectArgsBuf, RhiResourceState.UnorderedAccess, RhiResourceState.IndirectArgument);
        cmd.ResourceBarrier(_barriers2);

        // 3a. SW Compute Rasterize micro-triangle clusters into 64-bit VisBuffer
        cmd.SetPipeline(_rasterPso);
        cmd.SetConstantBuffer(1, cbBuf);
        cmd.SetShaderResourceBuffer(2, _clusterBuf);
        cmd.SetUnorderedAccessBuffer(5, _visBuf);
        cmd.DispatchIndirect(_indirectArgsBuf, argsOffsetBytes: 0);

        // UAV barrier between compute SW raster and graphics HW raster writes to VisBuffer
        _barriers1[0] = RhiResourceBarrier.Transition(_visBuf, RhiResourceState.UnorderedAccess, RhiResourceState.UnorderedAccess);
        cmd.ResourceBarrier(_barriers1);

        // 3b. HW Graphics Rasterize large/near-plane clusters into the exact same 64-bit VisBuffer
        cmd.SetRenderTargets([]);
        cmd.SetViewport(new RhiViewport(0, 0, _width, _height));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)_width, (int)_height));
        cmd.SetPipeline(_hwRasterPso);
        cmd.SetConstantBuffer(1, cbBuf);
        cmd.SetShaderResourceBuffer(2, _clusterBuf);
        cmd.SetUnorderedAccessBuffer(5, _visBuf);
        cmd.DrawIndirect(_indirectArgsBuf, maxCommandCount: 1, argsOffsetBytes: 16);

        // 4. Transition VisBuffer UAV -> SRV and resolve to BackBuffer
        _barriers1[0] = RhiResourceBarrier.Transition(_visBuf, RhiResourceState.UnorderedAccess, RhiResourceState.ShaderResource);
        cmd.ResourceBarrier(_barriers1);

        _rtScratch[0] = ctx.GetTexture(_backBuffer);
        cmd.SetRenderTargets(_rtScratch);
        cmd.SetViewport(new RhiViewport(0, 0, _width, _height));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)_width, (int)_height));
        cmd.SetPipeline(_resolvePso);
        cmd.SetConstantBuffer(1, cbBuf);
        cmd.SetShaderResourceBuffer(2, _clusterBuf);
        cmd.SetShaderResourceBuffer(3, _visBuf);
        cmd.DrawInstanced(3);
    }

    public void Dispose()
    {
        if (_device is null) return;
        if (_clusterBuf.IsValid) _device.DestroyBuffer(_clusterBuf);
        if (_vertexPosBuf.IsValid) _device.DestroyBuffer(_vertexPosBuf);
        if (_vertexNormBuf.IsValid) _device.DestroyBuffer(_vertexNormBuf);
        if (_indexBuf.IsValid) _device.DestroyBuffer(_indexBuf);
        if (_visBuf.IsValid) _device.DestroyBuffer(_visBuf);
        if (_visibleClustersBuf.IsValid) _device.DestroyBuffer(_visibleClustersBuf);
        if (_indirectArgsBuf.IsValid) _device.DestroyBuffer(_indirectArgsBuf);
        for (int i = 0; i < FrameSlots; i++)
        {
            if (_cbs[i].IsValid) _device.DestroyBuffer(_cbs[i]);
            if (_pageFlagsBufs[i].IsValid) _device.DestroyBuffer(_pageFlagsBufs[i]);
        }
        if (_clearPso.IsValid) _device.DestroyPipeline(_clearPso);
        if (_cullPso.IsValid) _device.DestroyPipeline(_cullPso);
        if (_rasterPso.IsValid) _device.DestroyPipeline(_rasterPso);
        if (_hwRasterPso.IsValid) _device.DestroyPipeline(_hwRasterPso);
        if (_resolvePso.IsValid) _device.DestroyPipeline(_resolvePso);
        _device = null;
    }
}
