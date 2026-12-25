using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Content.VirtualGeometry;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;

namespace Aibou.Rendering.VirtualGeometry;

/// <summary>
/// Implements a GPU-driven virtualized geometry pass executing per-cluster DAG LOD-cut selection, compute software rasterization into a packed atomic Visibility Buffer, and fullscreen cluster-shaded resolve.
/// </summary>
public sealed class VirtualizedGeometryPass : IRenderPass, IDisposable
{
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

    /// <summary>Gets the pass name used in render-graph diagnostics and GPU timing scopes.</summary>
    public string Name => "VirtualizedGeometryVisBufferPass";
    /// <summary>Gets the stage.</summary>
    public RenderPassStage Stage => RenderPassStage.Geometry;
    /// <summary>Gets or sets the error threshold.</summary>
    public float ErrorThreshold { get; set; } = 1.5f;
    /// <summary>Gets or sets the hw raster threshold px.</summary>
    public float HwRasterThresholdPx { get; set; } = 8.0f;
    /// <summary>Gets or sets the visualization mode.</summary>
    public uint VisualizationMode { get; set; }
    /// <summary>The debug cluster colors.</summary>
    public bool DebugClusterColors
    {
        get => VisualizationMode == 1u;
        set => VisualizationMode = value ? 1u : 0u;
    }
    /// <summary>Gets or sets the page pool.</summary>
    public VirtualGeometryPagePool? PagePool { get; private set; }

    /// <summary>Initializes a new instance of <see cref="VirtualizedGeometryPass"/>.</summary>
    public VirtualizedGeometryPass(uint width, uint height)
    {
        _width = width;
        _height = height;
    }

    /// <summary>Initializes this subsystem with the host services before its first tick.</summary>
    public void Initialize(IRhiDevice device, IShaderCompiler compiler, VirtualGeometryMesh dagMesh, int maxResidentPages = 0) =>
        Initialize(device, compiler, dagMesh, maxResidentPages, materialShader: null);

    /// <summary>
    /// Initializes this pass for a material shader, rejecting surface hooks that the visibility-buffer path cannot evaluate.
    /// </summary>
    public void Initialize(
        IRhiDevice device,
        IShaderCompiler compiler,
        VirtualGeometryMesh dagMesh,
        int maxResidentPages,
        ShaderAsset? materialShader)
    {
        if (materialShader is not null &&
            (materialShader.MaxDisplacement > 0f ||
             materialShader.HasCoverage ||
             materialShader.HasEvaluator ||
             materialShader.HasLightEvaluator))
        {
            throw new NotSupportedException(
                $"Virtualized geometry does not evaluate vertex modifiers, material coverage, or light evaluators for '{materialShader.Name}'.");
        }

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

        _clusterBuf = device.CreateBuffer(new RhiBufferDesc((ulong)dagMesh.Clusters.Length * 64UL, RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst, RhiHeapType.Default, 64));
        device.UploadBufferData<VirtualClusterNode>(_clusterBuf, dagMesh.Clusters);

        _vertexPosBuf = device.CreateBuffer(new RhiBufferDesc((ulong)positions.Length * 16UL, RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst, RhiHeapType.Default, 4));
        device.UploadBufferData<Vector4>(_vertexPosBuf, positions);

        _vertexNormBuf = device.CreateBuffer(new RhiBufferDesc((ulong)normals.Length * 16UL, RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst, RhiHeapType.Default, 4));
        device.UploadBufferData<Vector4>(_vertexNormBuf, normals);

        _indexBuf = device.CreateBuffer(new RhiBufferDesc((ulong)dagMesh.Indices.Length * sizeof(uint), RhiBufferUsage.ShaderResource | RhiBufferUsage.CopyDst, RhiHeapType.Default, 4));
        device.UploadBufferData<uint>(_indexBuf, dagMesh.Indices);

        _visBuf = device.CreateBuffer(new RhiBufferDesc((ulong)_width * _height * sizeof(ulong), RhiBufferUsage.UnorderedAccess | RhiBufferUsage.ShaderResource, RhiHeapType.Default, 8));
        _visibleClustersBuf = device.CreateBuffer(new RhiBufferDesc((ulong)System.Math.Max(1u, _clusterCount) * 2UL * sizeof(uint), RhiBufferUsage.UnorderedAccess | RhiBufferUsage.ShaderResource, RhiHeapType.Default, 4));
        _indirectArgsBuf = device.CreateBuffer(new RhiBufferDesc(32, RhiBufferUsage.UnorderedAccess | RhiBufferUsage.IndirectArgument, RhiHeapType.Default, 4));
        for (int i = 0; i < FrameSlots; i++)
        {
            _cbs[i] = device.CreateBuffer(new RhiBufferDesc(256, RhiBufferUsage.Constant, RhiHeapType.Upload));
        }

        var clearCs = compiler.Compile(new ShaderCompileRequest("ClearVisCS", VisBufferShader.Hlsl, "ClearVisCS", ShaderStage.Compute, TargetProfile: "6_6"));
        var cullCs = compiler.Compile(new ShaderCompileRequest("DagCullCS", DagCullShader.Hlsl, "DagCullCS", ShaderStage.Compute, TargetProfile: "6_6"));
        var rasterCs = compiler.Compile(new ShaderCompileRequest("DagSwRasterCS", VisBufferShader.Hlsl, "DagSwRasterCS", ShaderStage.Compute, TargetProfile: "6_6"));
        var hwVs = compiler.Compile(new ShaderCompileRequest("HwVisVS", VisBufferShader.Hlsl, "HwVisVS", ShaderStage.Vertex, TargetProfile: "6_6"));
        var hwPs = compiler.Compile(new ShaderCompileRequest("HwVisPS", VisBufferShader.Hlsl, "HwVisPS", ShaderStage.Pixel, TargetProfile: "6_6"));
        var resVs = compiler.Compile(new ShaderCompileRequest("VisResolveVS", VisBufferShader.Hlsl, "ResolveVS", ShaderStage.Vertex, TargetProfile: "6_6"));
        var resPs = compiler.Compile(new ShaderCompileRequest("VisResolvePS", VisBufferShader.Hlsl, "ResolvePS", ShaderStage.Pixel, TargetProfile: "6_6"));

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

    /// <summary>Creates per-frame resources and configures the pass before execution.</summary>
    public void Setup(RenderGraphBuilder builder)
    {
        _backBuffer = builder.FindTexture("BackBuffer");
        builder.UseTexture(_backBuffer, RhiResourceState.RenderTarget);
    }

    /// <summary>Runs this system for its scheduled world phase.</summary>
    public void Execute(RenderGraphContext context)
    {
        if (_clusterCount == 0 || !_visBuf.IsValid)
        {
            return;
        }

        var cmd = context.CommandList;

        var proj = context.Scene.Camera.ProjectionMatrix;
        float p00 = System.MathF.Abs(proj.M11);
        float p11 = System.MathF.Abs(proj.M22);
        float projScaleY = p11 * _height * 0.5f;
        bool isOrthographic = context.Scene.Camera.ProjectionType == CameraProjectionType.Orthographic;
        int frameSlot = (int)(context.FrameIndex % FrameSlots);
        var cbBuf = _cbs[frameSlot];
        uint pageFlagsBindlessIdx = 0u;
        uint useStreaming = 0u;

        if (PagePool is not null && _pageFlagsBufs[frameSlot].IsValid)
        {
            PagePool.UpdateStreaming(context.Scene.Camera.Position, ErrorThreshold, projScaleY, isOrthographic);
            context.Device.UploadBufferData<uint>(_pageFlagsBufs[frameSlot], PagePool.GpuPageFlags);
            PagePool.MarkUploaded();
            pageFlagsBindlessIdx = context.Device.GetBindlessIndex(_pageFlagsBufs[frameSlot]).Index;
            useStreaming = 1u;
        }

        var cb = new VisBufferConstants
        {
            ViewProj = Matrix4x4.Transpose(context.Scene.Camera.ViewProjectionMatrix),
            CameraPos = new Vector4(context.Scene.Camera.Position, 1f),
            ViewportWidth = _width,
            ViewportHeight = _height,
            ClusterCount = _clusterCount,
            IndicesBindlessIdx = context.Device.GetBindlessIndex(_indexBuf).Index,
            ErrorThresholdPixels = ErrorThreshold,
            VisibleClustersBindlessIdx = context.Device.GetBindlessIndex(_visibleClustersBuf).Index,
            ProjScaleY = projScaleY,
            VertexNormalsBindlessIdx = context.Device.GetBindlessIndex(_vertexNormBuf).Index,
            ClustersBindlessIdx = context.Device.GetBindlessIndex(_clusterBuf).Index,
            VertexPositionsBindlessIdx = context.Device.GetBindlessIndex(_vertexPosBuf).Index,
            DebugMode = VisualizationMode,
            FrustumScaleX = isOrthographic ? p00 : System.MathF.Sqrt(p00 * p00 + 1f),
            FrustumScaleY = isOrthographic ? p11 : System.MathF.Sqrt(p11 * p11 + 1f),
            HwRasterThresholdPx = HwRasterThresholdPx,
            PageFlagsBindlessIdx = pageFlagsBindlessIdx,
            UsePageStreaming = useStreaming,
            IsOrthographic = isOrthographic ? 1u : 0u
        };
        context.Device.UploadBufferData(cbBuf, MemoryMarshal.CreateReadOnlySpan(ref cb, 1));

        // Note: GPU buffers implicitly decay to COMMON after command list execution and promote to UAV on first use.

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

        _rtScratch[0] = context.GetTexture(_backBuffer);
        cmd.SetRenderTargets(_rtScratch);
        cmd.SetViewport(new RhiViewport(0, 0, _width, _height));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)_width, (int)_height));
        cmd.SetPipeline(_resolvePso);
        cmd.SetConstantBuffer(1, cbBuf);
        cmd.SetShaderResourceBuffer(2, _clusterBuf);
        cmd.SetShaderResourceBuffer(3, _visBuf);
        cmd.DrawInstanced(3);
    }

    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose()
    {
        if (_device is null)
        {
            return;
        }

        if (_clusterBuf.IsValid)
        {
            _device.DestroyBuffer(_clusterBuf);
        }

        if (_vertexPosBuf.IsValid)
        {
            _device.DestroyBuffer(_vertexPosBuf);
        }

        if (_vertexNormBuf.IsValid)
        {
            _device.DestroyBuffer(_vertexNormBuf);
        }

        if (_indexBuf.IsValid)
        {
            _device.DestroyBuffer(_indexBuf);
        }

        if (_visBuf.IsValid)
        {
            _device.DestroyBuffer(_visBuf);
        }

        if (_visibleClustersBuf.IsValid)
        {
            _device.DestroyBuffer(_visibleClustersBuf);
        }

        if (_indirectArgsBuf.IsValid)
        {
            _device.DestroyBuffer(_indirectArgsBuf);
        }

        for (int i = 0; i < FrameSlots; i++)
        {
            if (_cbs[i].IsValid)
            {
                _device.DestroyBuffer(_cbs[i]);
            }

            if (_pageFlagsBufs[i].IsValid)
            {
                _device.DestroyBuffer(_pageFlagsBufs[i]);
            }
        }
        if (_clearPso.IsValid)
        {
            _device.DestroyPipeline(_clearPso);
        }

        if (_cullPso.IsValid)
        {
            _device.DestroyPipeline(_cullPso);
        }

        if (_rasterPso.IsValid)
        {
            _device.DestroyPipeline(_rasterPso);
        }

        if (_hwRasterPso.IsValid)
        {
            _device.DestroyPipeline(_hwRasterPso);
        }

        if (_resolvePso.IsValid)
        {
            _device.DestroyPipeline(_resolvePso);
        }

        _device = null;
    }
}
