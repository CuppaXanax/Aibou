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
        float    ErrorThreshold;
        uint     VisibleClustersBindlessIdx;
        uint     Pad1;
        uint     Pad2;
    };

    StructuredBuffer<ClusterNode> Clusters           : register(t0, space0);
    RWStructuredBuffer<uint>      VisibleClustersUav : register(u0, space0);
    RWStructuredBuffer<uint>      IndirectArgsUav    : register(u1, space0);

    [numthreads(64, 1, 1)]
    void DagCullCS(uint3 dtid : SV_DispatchThreadID)
    {
        uint clusterIdx = dtid.x;
        if (clusterIdx >= ClusterCount) return;

        ClusterNode c = Clusters[clusterIdx];

        // 1. Monotonic screen-space error DAG cut selection
        float dist = max(0.5, length(CameraPos.xyz - c.BoundsCenter) - c.BoundsRadius);
        float projectedError = ErrorThreshold * dist * 0.15;
        if (!(c.SelfError <= projectedError && c.ParentError > projectedError))
            return;

        // 2. Conservative clip-space frustum sphere cull
        float4 clipCenter = mul(float4(c.BoundsCenter, 1.0), ViewProj);
        float rClip = c.BoundsRadius * 1.6;
        if (clipCenter.w < -rClip) return;
        if (abs(clipCenter.x) > clipCenter.w + rClip || abs(clipCenter.y) > clipCenter.w + rClip)
            return;

        // 3. Compact into VisibleClusters list & increment DispatchIndirect X count
        uint slot;
        InterlockedAdd(IndirectArgsUav[0], 1u, slot);
        VisibleClustersUav[slot] = clusterIdx;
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
        float    ErrorThreshold;
        uint     VisibleClustersBindlessIdx;
        uint     Pad1;
        uint     Pad2;
    };

    StructuredBuffer<ClusterNode> Clusters        : register(t0, space0);
    StructuredBuffer<float4>      VertexPositions : register(t1, space0);
    StructuredBuffer<uint>        BindlessUints[] : register(t0, space1);
    RWStructuredBuffer<uint>      VisBufferUav    : register(u0, space0);
    RWStructuredBuffer<uint>      IndirectArgsUav : register(u1, space0);

    [numthreads(8, 8, 1)]
    void ClearVisCS(uint3 dtid : SV_DispatchThreadID)
    {
        if (dtid.x == 0 && dtid.y == 0)
        {
            IndirectArgsUav[0] = 0u;
            IndirectArgsUav[1] = 1u;
            IndirectArgsUav[2] = 1u;
        }
        if (dtid.x >= ViewportWidth || dtid.y >= ViewportHeight) return;
        VisBufferUav[dtid.y * ViewportWidth + dtid.x] = 0u;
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
        for (uint t = localId.x; t < c.TriangleCount; t += 64)
        {
            uint baseIdx = c.IndexOffset + t * 3;
            float3 p0 = VertexPositions[indices[baseIdx + 0]].xyz;
            float3 p1 = VertexPositions[indices[baseIdx + 1]].xyz;
            float3 p2 = VertexPositions[indices[baseIdx + 2]].xyz;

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
                        uint invDepth16 = (uint)((1.0 - depth) * 65535.0);
                        uint packed = (invDepth16 << 16) | ((clusterIdx + 1u) & 0xFFFFu);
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

    StructuredBuffer<uint> VisBufferSrv : register(t0, space0);

    float4 ResolvePS(VSOut input) : SV_TARGET0
    {
        uint px = min((uint)(input.UV.x * ViewportWidth), ViewportWidth - 1);
        uint py = min((uint)(input.UV.y * ViewportHeight), ViewportHeight - 1);
        uint packed = VisBufferSrv[py * ViewportWidth + px];
        if (packed == 0u) return float4(0.08, 0.12, 0.20, 1.0);

        uint clusterId = packed & 0xFFFFu;
        float depthShade = ((packed >> 16) / 65535.0) * 0.65 + 0.35;
        // Hash cluster ID into distinct pastel cluster visualization color
        float3 col = float3(
            frac(clusterId * 0.3183099),
            frac(clusterId * 0.6180339),
            frac(clusterId * 0.1913417)) * 0.75 + 0.25;
        return float4(col * depthShade, 1.0);
    }
    """;

    private readonly uint _width;
    private readonly uint _height;
    private IRhiDevice? _device;
    private RenderGraphResourceId _backBuffer;

    private RhiPipelineHandle _clearPso;
    private RhiPipelineHandle _cullPso;
    private RhiPipelineHandle _rasterPso;
    private RhiPipelineHandle _resolvePso;

    private RhiBufferHandle _clusterBuf;
    private RhiBufferHandle _vertexPosBuf;
    private RhiBufferHandle _indexBuf;
    private RhiBufferHandle _visBuf;
    private RhiBufferHandle _visibleClustersBuf;
    private RhiBufferHandle _indirectArgsBuf;
    private RhiBufferHandle _cb;
    private uint _clusterCount;

    private readonly RhiTextureHandle[] _rtScratch = new RhiTextureHandle[1];
    private readonly RhiResourceBarrier[] _barriers1 = new RhiResourceBarrier[1];
    private readonly RhiResourceBarrier[] _barriers2 = new RhiResourceBarrier[2];
    private readonly RhiResourceBarrier[] _barriers3 = new RhiResourceBarrier[3];

    public string Name => "VirtualizedGeometryVisBufferPass";
    public RenderPassStage Stage => RenderPassStage.Geometry;
    public float ErrorThreshold { get; set; } = 0.01f;

    public VirtualizedGeometryPass(uint width, uint height)
    {
        _width = width;
        _height = height;
    }

    public void Initialize(IRhiDevice device, IShaderCompiler compiler, VirtualGeometryMesh dagMesh)
    {
        _device = device;
        _clusterCount = (uint)dagMesh.Clusters.Length;

        var positions = new Vector4[dagMesh.Vertices.Length];
        for (int i = 0; i < dagMesh.Vertices.Length; i++)
            positions[i] = new Vector4(dagMesh.Vertices[i].Position, 1f);

        _clusterBuf = device.CreateBuffer(new RhiBufferDesc((ulong)(dagMesh.Clusters.Length * 64), RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst, RhiHeapType.Default, 64));
        device.UploadBufferData<VirtualClusterNode>(_clusterBuf, dagMesh.Clusters);

        _vertexPosBuf = device.CreateBuffer(new RhiBufferDesc((ulong)(positions.Length * 16), RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst, RhiHeapType.Default, 16));
        device.UploadBufferData<Vector4>(_vertexPosBuf, positions);

        _indexBuf = device.CreateBuffer(new RhiBufferDesc((ulong)(dagMesh.Indices.Length * sizeof(uint)), RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst, RhiHeapType.Default, 4));
        device.UploadBufferData<uint>(_indexBuf, dagMesh.Indices);

        _visBuf = device.CreateBuffer(new RhiBufferDesc((ulong)_width * _height * sizeof(uint), RhiBufferUsage.UnorderedAccess | RhiBufferUsage.ShaderResource, RhiHeapType.Default, 4));
        _visibleClustersBuf = device.CreateBuffer(new RhiBufferDesc((ulong)System.Math.Max(1u, _clusterCount) * sizeof(uint), RhiBufferUsage.UnorderedAccess | RhiBufferUsage.ShaderResource, RhiHeapType.Default, 4));
        _indirectArgsBuf = device.CreateBuffer(new RhiBufferDesc(16, RhiBufferUsage.UnorderedAccess | RhiBufferUsage.IndirectArgument, RhiHeapType.Default, 4));
        _cb = device.CreateBuffer(new RhiBufferDesc(256, RhiBufferUsage.Constant, RhiHeapType.Upload));

        var clearCs = compiler.Compile(new ShaderCompileRequest("ClearVisCS", VisBufferHlsl, "ClearVisCS", ShaderStage.Compute));
        var cullCs = compiler.Compile(new ShaderCompileRequest("DagCullCS", DagCullHlsl, "DagCullCS", ShaderStage.Compute));
        var rasterCs = compiler.Compile(new ShaderCompileRequest("DagSwRasterCS", VisBufferHlsl, "DagSwRasterCS", ShaderStage.Compute));
        var resVs = compiler.Compile(new ShaderCompileRequest("VisResolveVS", VisBufferHlsl, "ResolveVS", ShaderStage.Vertex));
        var resPs = compiler.Compile(new ShaderCompileRequest("VisResolvePS", VisBufferHlsl, "ResolvePS", ShaderStage.Pixel));

        _clearPso = device.CreateComputePipeline(new RhiComputePipelineDesc { ComputeShaderBytecode = clearCs.Bytecode });
        _cullPso = device.CreateComputePipeline(new RhiComputePipelineDesc { ComputeShaderBytecode = cullCs.Bytecode });
        _rasterPso = device.CreateComputePipeline(new RhiComputePipelineDesc { ComputeShaderBytecode = rasterCs.Bytecode });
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

        var cb = new VisBufferConstants
        {
            ViewProj = Matrix4x4.Transpose(ctx.Scene.Camera.ViewProjectionMatrix),
            CameraPos = new Vector4(ctx.Scene.Camera.Position, 1f),
            ViewportWidth = _width,
            ViewportHeight = _height,
            ClusterCount = _clusterCount,
            IndicesBindlessIdx = ctx.Device.GetBindlessIndex(_indexBuf).Index,
            ErrorThreshold = ErrorThreshold,
            VisibleClustersBindlessIdx = ctx.Device.GetBindlessIndex(_visibleClustersBuf).Index
        };
        ctx.Device.UploadBufferData(_cb, MemoryMarshal.CreateReadOnlySpan(ref cb, 1));

        if (ctx.FrameIndex > 1)
        {
            _barriers3[0] = RhiResourceBarrier.Transition(_visBuf, RhiResourceState.ShaderResource, RhiResourceState.UnorderedAccess);
            _barriers3[1] = RhiResourceBarrier.Transition(_visibleClustersBuf, RhiResourceState.ShaderResource, RhiResourceState.UnorderedAccess);
            _barriers3[2] = RhiResourceBarrier.Transition(_indirectArgsBuf, RhiResourceState.IndirectArgument, RhiResourceState.UnorderedAccess);
            cmd.ResourceBarrier(_barriers3);
        }

        // 1. Clear Visibility Buffer & reset DispatchIndirect args to (0, 1, 1)
        cmd.SetPipeline(_clearPso);
        cmd.SetConstantBuffer(1, _cb);
        cmd.SetUnorderedAccessBuffer(5, _visBuf);
        cmd.SetUnorderedAccessBuffer(6, _indirectArgsBuf);
        cmd.Dispatch((_width + 7) / 8, (_height + 7) / 8, 1);

        // UAV barrier so IndirectArgs reset completes before DagCullCS atomic increments
        _barriers2[0] = RhiResourceBarrier.Transition(_visBuf, RhiResourceState.UnorderedAccess, RhiResourceState.UnorderedAccess);
        _barriers2[1] = RhiResourceBarrier.Transition(_indirectArgsBuf, RhiResourceState.UnorderedAccess, RhiResourceState.UnorderedAccess);
        cmd.ResourceBarrier(_barriers2);

        // 2. Compact GPU Cluster DAG LOD-cut + frustum cull (1 thread per cluster)
        cmd.SetPipeline(_cullPso);
        cmd.SetConstantBuffer(1, _cb);
        cmd.SetShaderResourceBuffer(2, _clusterBuf);
        cmd.SetUnorderedAccessBuffer(5, _visibleClustersBuf);
        cmd.SetUnorderedAccessBuffer(6, _indirectArgsBuf);
        cmd.Dispatch((_clusterCount + 63) / 64, 1, 1);

        // Transition culled cluster list & indirect args for DispatchIndirect SW rasterization
        _barriers2[0] = RhiResourceBarrier.Transition(_visibleClustersBuf, RhiResourceState.UnorderedAccess, RhiResourceState.ShaderResource);
        _barriers2[1] = RhiResourceBarrier.Transition(_indirectArgsBuf, RhiResourceState.UnorderedAccess, RhiResourceState.IndirectArgument);
        cmd.ResourceBarrier(_barriers2);

        // 3. DispatchIndirect Compute Software Rasterize ONLY for visible cut clusters
        cmd.SetPipeline(_rasterPso);
        cmd.SetConstantBuffer(1, _cb);
        cmd.SetShaderResourceBuffer(2, _clusterBuf);
        cmd.SetShaderResourceBuffer(3, _vertexPosBuf);
        cmd.SetUnorderedAccessBuffer(5, _visBuf);
        cmd.DispatchIndirect(_indirectArgsBuf);

        // 4. Transition VisBuffer UAV -> SRV and resolve to BackBuffer
        _barriers1[0] = RhiResourceBarrier.Transition(_visBuf, RhiResourceState.UnorderedAccess, RhiResourceState.ShaderResource);
        cmd.ResourceBarrier(_barriers1);

        _rtScratch[0] = ctx.GetTexture(_backBuffer);
        cmd.SetRenderTargets(_rtScratch);
        cmd.SetViewport(new RhiViewport(0, 0, _width, _height));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)_width, (int)_height));
        cmd.SetPipeline(_resolvePso);
        cmd.SetConstantBuffer(1, _cb);
        cmd.SetShaderResourceBuffer(2, _visBuf);
        cmd.DrawInstanced(3);
    }

    public void Dispose()
    {
        if (_device is null) return;
        if (_clusterBuf.IsValid) _device.DestroyBuffer(_clusterBuf);
        if (_vertexPosBuf.IsValid) _device.DestroyBuffer(_vertexPosBuf);
        if (_indexBuf.IsValid) _device.DestroyBuffer(_indexBuf);
        if (_visBuf.IsValid) _device.DestroyBuffer(_visBuf);
        if (_visibleClustersBuf.IsValid) _device.DestroyBuffer(_visibleClustersBuf);
        if (_indirectArgsBuf.IsValid) _device.DestroyBuffer(_indirectArgsBuf);
        if (_cb.IsValid) _device.DestroyBuffer(_cb);
        if (_clearPso.IsValid) _device.DestroyPipeline(_clearPso);
        if (_cullPso.IsValid) _device.DestroyPipeline(_cullPso);
        if (_rasterPso.IsValid) _device.DestroyPipeline(_rasterPso);
        if (_resolvePso.IsValid) _device.DestroyPipeline(_resolvePso);
        _device = null;
    }
}
