using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Content.VirtualGeometry;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.RHI;

namespace Aibou.Rendering.VirtualGeometry;

/// <summary>
/// Implements a GPU-driven virtualized geometry pass executing per-cluster DAG LOD-cut selection, compute software rasterization into a packed atomic Visibility Buffer, and fullscreen cluster-shaded resolve.
/// </summary>
public sealed class VirtualizedGeometryPass : IRenderPass, IDisposable
{
    private readonly uint _width;
    private readonly uint _height;
    private IRHIDevice? _device;
    private RenderGraphResourceId _backBuffer;

    private RHIPipelineHandle _clearPso;
    private RHIPipelineHandle _cullPso;
    private RHIPipelineHandle _rasterPso;
    private RHIPipelineHandle _hwRasterPso;
    private RHIPipelineHandle _resolvePso;

    private const int FrameSlots = 3;
    private RHIBufferHandle _clusterBuf;
    private RHIBufferHandle _vertexPosBuf;
    private RHIBufferHandle _vertexNormBuf;
    private RHIBufferHandle _vertexColorBuf;
    private Vector4[] _sourceVertexColors = [];
    private Vector4[] _effectiveVertexColors = [];
    private Vector4 _uploadedBaseColor = new(float.NaN);
    private RHIBufferHandle _indexBuf;
    private RHIBufferHandle _visBuf;
    private RHIBufferHandle _visibleClustersBuf;
    private RHIBufferHandle _indirectArgsBuf;
    private readonly RHIBufferHandle[] _cbs = new RHIBufferHandle[FrameSlots];
    private PagedVisibility? _paged;
    private RenderGraphResourceId _visibility;
    private RenderGraphResourceId _pageDepth;
    private uint _clusterCount;

    private readonly RHITextureHandle[] _rtScratch = new RHITextureHandle[1];
    private readonly RHIResourceBarrier[] _barriers1 = new RHIResourceBarrier[1];
    private readonly RHIResourceBarrier[] _barriers2 = new RHIResourceBarrier[2];

    /// <summary>Gets the pass name used in render-graph diagnostics and GPU timing scopes.</summary>
    public string Name => "VirtualizedGeometryVisBufferPass";
    /// <summary>Gets the stage.</summary>
    public RenderPassStage Stage => RenderPassStage.Geometry;
    /// <summary>Gets or sets the error threshold.</summary>
    public float ErrorThreshold { get; set; } = 1.5f;
    /// <summary>Gets or sets the hw raster threshold px.</summary>
    public float HwRasterThresholdPx { get; set; } = 8.0f;
    /// <summary>Linear material base-color multiplier used by the visibility resolve.</summary>
    public Vector4 BaseColor { get; set; } = Vector4.One;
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
    /// <summary>Global position of mesh-local zero for streamed geometry.</summary>
    public Aibou.Core.Math.WorldOrigin MeshOrigin { get; set; }
    /// <summary>Optional caller-owned texture cache for streamed geometry.</summary>
    public VirtualTextureResidency? TextureCache { get; set; }
    /// <summary>Optional caller-owned directional shadow cache in mesh coordinates.</summary>
    public VirtualShadowCache? ShadowCache { get; set; }
    /// <summary>Submitted triangles in the most recent paged draw.</summary>
    public int SubmittedTriangles => _paged?.SubmittedTriangles ?? 0;
    /// <summary>Reserved GPU geometry bytes across all streaming frame slots.</summary>
    public long GeometryBufferBytes => _paged?.GeometryBufferBytes ?? 0;
    /// <summary>Geometry and baked shading bytes uploaded in the last paged frame.</summary>
    public int UploadedBytesLastFrame => _paged?.UploadedBytes ?? 0;

    /// <summary>Initializes a new instance of <see cref="VirtualizedGeometryPass"/>.</summary>
    public VirtualizedGeometryPass(uint width, uint height)
    {
        _width = width;
        _height = height;
    }

    /// <summary>Initializes this subsystem with the host services before its first tick.</summary>
    public void Initialize(IRHIDevice device, IShaderCompiler compiler, VirtualGeometryMesh dagMesh, int maxResidentPages = 0) =>
        Initialize(device, compiler, dagMesh, maxResidentPages, materialShader: null);

    /// <summary>
    /// Initializes this pass for a material shader, rejecting surface hooks that the visibility-buffer path cannot evaluate.
    /// </summary>
    public void Initialize(
        IRHIDevice device,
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

        ArgumentOutOfRangeException.ThrowIfNegative(maxResidentPages);
        if (_device is not null || dagMesh.Clusters.Length == 0)
        {
            throw new InvalidOperationException("Initialize once with a nonempty cooked mesh.");
        }
        if (maxResidentPages > 0)
        {
            var table = VirtualGeometryPageTable.Build(dagMesh);
            PagePool = new VirtualGeometryPagePool(dagMesh, table, maxResidentPages);
            _paged = new PagedVisibility(device, compiler, dagMesh, PagePool);
            _device = device;
            return;
        }
        _device = device;
        _clusterCount = (uint)dagMesh.Clusters.Length;

        var positions = new Vector4[dagMesh.Vertices.Length];
        var normals = new Vector4[dagMesh.Vertices.Length];
        var colors = new Vector4[dagMesh.Vertices.Length];
        _sourceVertexColors = new Vector4[dagMesh.Vertices.Length];
        _effectiveVertexColors = colors;
        for (int i = 0; i < dagMesh.Vertices.Length; i++)
        {
            positions[i] = new Vector4(dagMesh.Vertices[i].Position, 1f);
            normals[i] = new Vector4(dagMesh.Vertices[i].Normal, 0f);
            Vector4 color = dagMesh.Vertices[i].Color;
            _sourceVertexColors[i] = color == Vector4.Zero ? Vector4.One : color;
            colors[i] = _sourceVertexColors[i] * BaseColor;
        }
        _uploadedBaseColor = BaseColor;

        _clusterBuf = device.CreateBuffer(new RHIBufferDesc((ulong)dagMesh.Clusters.Length * 64UL, RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst, RHIHeapType.Default, 64));
        device.UploadBufferData<VirtualClusterNode>(_clusterBuf, dagMesh.Clusters);

        _vertexPosBuf = device.CreateBuffer(new RHIBufferDesc((ulong)positions.Length * 16UL, RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst, RHIHeapType.Default, 4));
        device.UploadBufferData<Vector4>(_vertexPosBuf, positions);

        _vertexNormBuf = device.CreateBuffer(new RHIBufferDesc((ulong)normals.Length * 16UL, RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst, RHIHeapType.Default, 4));
        device.UploadBufferData<Vector4>(_vertexNormBuf, normals);

        _vertexColorBuf = device.CreateBuffer(new RHIBufferDesc((ulong)colors.Length * 16UL, RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst, RHIHeapType.Default, 4));
        device.UploadBufferData<Vector4>(_vertexColorBuf, colors);

        _indexBuf = device.CreateBuffer(new RHIBufferDesc((ulong)dagMesh.Indices.Length * sizeof(uint), RHIBufferUsage.ShaderResource | RHIBufferUsage.CopyDst, RHIHeapType.Default, 4));
        device.UploadBufferData<uint>(_indexBuf, dagMesh.Indices);

        _visBuf = device.CreateBuffer(new RHIBufferDesc((ulong)_width * _height * sizeof(ulong), RHIBufferUsage.UnorderedAccess | RHIBufferUsage.ShaderResource, RHIHeapType.Default, 8));
        _visibleClustersBuf = device.CreateBuffer(new RHIBufferDesc((ulong)System.Math.Max(1u, _clusterCount) * 2UL * sizeof(uint), RHIBufferUsage.UnorderedAccess | RHIBufferUsage.ShaderResource, RHIHeapType.Default, 4));
        _indirectArgsBuf = device.CreateBuffer(new RHIBufferDesc(32, RHIBufferUsage.UnorderedAccess | RHIBufferUsage.IndirectArgument, RHIHeapType.Default, 4));
        for (int i = 0; i < FrameSlots; i++)
        {
            _cbs[i] = device.CreateBuffer(new RHIBufferDesc(256, RHIBufferUsage.Constant, RHIHeapType.Upload));
        }

        var clearCs = compiler.Compile(new ShaderCompileRequest("ClearVisCS", VisBufferShader.Hlsl, "ClearVisCS", ShaderStage.Compute, TargetProfile: "6_6"));
        var cullCs = compiler.Compile(new ShaderCompileRequest("DagCullCS", DagCullShader.Hlsl, "DagCullCS", ShaderStage.Compute, TargetProfile: "6_6"));
        var rasterCs = compiler.Compile(new ShaderCompileRequest("DagSwRasterCS", VisBufferShader.Hlsl, "DagSwRasterCS", ShaderStage.Compute, TargetProfile: "6_6"));
        var hwVs = compiler.Compile(new ShaderCompileRequest("HwVisVS", VisBufferShader.Hlsl, "HwVisVS", ShaderStage.Vertex, TargetProfile: "6_6"));
        var hwPs = compiler.Compile(new ShaderCompileRequest("HwVisPS", VisBufferShader.Hlsl, "HwVisPS", ShaderStage.Pixel, TargetProfile: "6_6"));
        var resVs = compiler.Compile(new ShaderCompileRequest("VisResolveVS", VisBufferShader.Hlsl, "ResolveVS", ShaderStage.Vertex, TargetProfile: "6_6"));
        var resPs = compiler.Compile(new ShaderCompileRequest("VisResolvePS", VisBufferShader.Hlsl, "ResolvePS", ShaderStage.Pixel, TargetProfile: "6_6"));

        _clearPso = device.CreateComputePipeline(new RHIComputePipelineDesc { ComputeShaderBytecode = clearCs.Bytecode });
        _cullPso = device.CreateComputePipeline(new RHIComputePipelineDesc { ComputeShaderBytecode = cullCs.Bytecode });
        _rasterPso = device.CreateComputePipeline(new RHIComputePipelineDesc { ComputeShaderBytecode = rasterCs.Bytecode });
        _hwRasterPso = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = hwVs.Bytecode,
            PixelShaderBytecode = hwPs.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [],
            DepthMode = RHIDepthMode.Disabled,
            CullMode = RHICullMode.None
        });
        _resolvePso = device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = resVs.Bytecode,
            PixelShaderBytecode = resPs.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RHIFormat.R8G8B8A8_UNorm],
            DepthMode = RHIDepthMode.Disabled,
            CullMode = RHICullMode.None
        });
    }

    /// <summary>Creates per-frame resources and configures the pass before execution.</summary>
    public void Setup(RenderGraphBuilder builder)
    {
        _backBuffer = builder.FindTexture("BackBuffer");
        builder.UseTexture(_backBuffer, RHIResourceState.RenderTarget);
        _visibility = builder.DeclareTransientTexture("PagedVisibility", new RHITextureDesc(_width, _height,
            RHIFormat.R16G16B16A16_Float, RHITextureUsage.ShaderResource | RHITextureUsage.RenderTarget));
        _pageDepth = builder.DeclareTransientTexture("PagedDepth", new RHITextureDesc(_width, _height,
            RHIFormat.D32_Float, RHITextureUsage.DepthStencil));
        builder.UseTexture(_visibility, RHIResourceState.ShaderResource);
        builder.UseTexture(_pageDepth, RHIResourceState.DepthWrite);
    }

    internal void RebuildOutputPipeline() => _paged?.RebuildOutputPipeline();

    /// <summary>Runs this system for its scheduled world phase.</summary>
    public void Execute(RenderGraphContext context)
    {
        if (_paged is not null)
        {
            _paged.Draw(context, this, context.GetTexture(_visibility), context.GetTexture(_pageDepth),
                context.GetTexture(_backBuffer), _width, _height);
            return;
        }
        if (_clusterCount == 0 || !_visBuf.IsValid)
        {
            return;
        }

        var cmd = context.CommandList;

        if (_uploadedBaseColor != BaseColor)
        {
            for (int i = 0; i < _sourceVertexColors.Length; i++)
            {
                _effectiveVertexColors[i] = _sourceVertexColors[i] * BaseColor;
            }
            context.Device.UploadBufferData<Vector4>(_vertexColorBuf, _effectiveVertexColors);
            _uploadedBaseColor = BaseColor;
        }

        var proj = context.Scene.Camera.ProjectionMatrix;
        float p00 = System.MathF.Abs(proj.M11);
        float p11 = System.MathF.Abs(proj.M22);
        float projScaleY = p11 * _height * 0.5f;
        bool isOrthographic = context.Scene.Camera.ProjectionType == CameraProjectionType.Orthographic;
        int frameSlot = (int)(context.FrameIndex % FrameSlots);
        var cbBuf = _cbs[frameSlot];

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
            VertexColorsBindlessIdx = context.Device.GetBindlessIndex(_vertexColorBuf).Index,
            DebugMode = VisualizationMode,
            FrustumScaleX = isOrthographic ? p00 : System.MathF.Sqrt(p00 * p00 + 1f),
            FrustumScaleY = isOrthographic ? p11 : System.MathF.Sqrt(p11 * p11 + 1f),
            HwRasterThresholdPx = HwRasterThresholdPx,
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
        _barriers2[0] = RHIResourceBarrier.Transition(_visBuf, RHIResourceState.UnorderedAccess, RHIResourceState.UnorderedAccess);
        _barriers2[1] = RHIResourceBarrier.Transition(_indirectArgsBuf, RHIResourceState.UnorderedAccess, RHIResourceState.UnorderedAccess);
        cmd.ResourceBarrier(_barriers2);

        // 2. Compact GPU Cluster DAG LOD-cut + frustum cull + HW/SW split (1 thread per cluster)
        cmd.SetPipeline(_cullPso);
        cmd.SetConstantBuffer(1, cbBuf);
        cmd.SetShaderResourceBuffer(2, _clusterBuf);
        cmd.SetUnorderedAccessBuffer(5, _visibleClustersBuf);
        cmd.SetUnorderedAccessBuffer(6, _indirectArgsBuf);
        cmd.Dispatch((_clusterCount + 63) / 64, 1, 1);

        // Transition culled cluster lists & indirect args for SW DispatchIndirect + HW DrawIndirect
        _barriers2[0] = RHIResourceBarrier.Transition(_visibleClustersBuf, RHIResourceState.UnorderedAccess, RHIResourceState.ShaderResource);
        _barriers2[1] = RHIResourceBarrier.Transition(_indirectArgsBuf, RHIResourceState.UnorderedAccess, RHIResourceState.IndirectArgument);
        cmd.ResourceBarrier(_barriers2);

        // 3a. SW Compute Rasterize micro-triangle clusters into 64-bit VisBuffer
        cmd.SetPipeline(_rasterPso);
        cmd.SetConstantBuffer(1, cbBuf);
        cmd.SetShaderResourceBuffer(2, _clusterBuf);
        cmd.SetUnorderedAccessBuffer(5, _visBuf);
        cmd.DispatchIndirect(_indirectArgsBuf, argsOffsetBytes: 0);

        // UAV barrier between compute SW raster and graphics HW raster writes to VisBuffer
        _barriers1[0] = RHIResourceBarrier.Transition(_visBuf, RHIResourceState.UnorderedAccess, RHIResourceState.UnorderedAccess);
        cmd.ResourceBarrier(_barriers1);

        // 3b. HW Graphics Rasterize large/near-plane clusters into the exact same 64-bit VisBuffer
        cmd.SetRenderTargets([]);
        cmd.SetViewport(new RHIViewport(0, 0, _width, _height));
        cmd.SetScissor(new RHIScissorRect(0, 0, (int)_width, (int)_height));
        cmd.SetPipeline(_hwRasterPso);
        cmd.SetConstantBuffer(1, cbBuf);
        cmd.SetShaderResourceBuffer(2, _clusterBuf);
        cmd.SetUnorderedAccessBuffer(5, _visBuf);
        cmd.DrawIndirect(_indirectArgsBuf, maxCommandCount: 1, argsOffsetBytes: 16);

        // 4. Transition VisBuffer UAV -> SRV and resolve to BackBuffer
        _barriers1[0] = RHIResourceBarrier.Transition(_visBuf, RHIResourceState.UnorderedAccess, RHIResourceState.ShaderResource);
        cmd.ResourceBarrier(_barriers1);

        _rtScratch[0] = context.GetTexture(_backBuffer);
        cmd.SetRenderTargets(_rtScratch);
        cmd.SetViewport(new RHIViewport(0, 0, _width, _height));
        cmd.SetScissor(new RHIScissorRect(0, 0, (int)_width, (int)_height));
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

        if (_paged is not null)
        {
            _paged.Dispose();
            _paged = null;
            PagePool = null;
            _device = null;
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

        if (_vertexColorBuf.IsValid)
        {
            _device.DestroyBuffer(_vertexColorBuf);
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
