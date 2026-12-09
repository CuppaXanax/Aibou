using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;

namespace Aibou.Rendering;

public sealed class RendererSubsystem : IEngineSubsystem
{
    private const int MaxCachedMeshes = 512;
    private const int MaxInstancesPerFrame = 256;
    private const int MaxBonesPerUpload = 128;

    private readonly RendererOptions _options;
    private readonly IRhiDevice _device;
    private readonly IShaderCompiler _compiler;
    private readonly IContentManager _content;
    private readonly IDeformationProvider? _deformationProvider;

    private readonly RenderGraph.RenderGraph _renderGraph;
    private readonly Dictionary<uint, GpuMeshRecord> _meshCache = new();
    private readonly Dictionary<uint, RhiTextureHandle> _textureCache = new();
    private readonly Matrix4x4[] _identityBones = new Matrix4x4[MaxBonesPerUpload];

    private RhiPipelineHandle _shadowPipeline;
    private RhiPipelineHandle _mainPipeline;
    private RhiPipelineHandle _postPipeline;

    // Triple-buffered upload buffers for per-draw FrameConstants (zero sync stalls, zero allocs)
    private readonly RhiBufferHandle[] _frameCbSlots = new RhiBufferHandle[3];
    private readonly RhiBufferHandle[] _currBoneBuffers = new RhiBufferHandle[3];
    private readonly RhiBufferHandle[] _prevBoneBuffers = new RhiBufferHandle[3];
    private const ulong FrameCbStride = 512; // 256-byte aligned > sizeof(FrameConstantBlock)

    private readonly RhiTextureHandle[] _mrtScratch = new RhiTextureHandle[2];
    private readonly uint[] _rootConstScratch = new uint[24];
    private bool _initialized;

    public string Name => "Aibou.Rendering";
    public int ExecutionOrder => 100;
    public RenderScene Scene { get; } = new();
    public RendererOptions Options => _options;
    public IRhiDevice RhiDevice => _device;
    public int DrawCallsLastFrame { get; private set; }
    public int RenderGraphPassesCount => _renderGraph.PassCount;
    public int RenderGraphBarriersLastFrame => _renderGraph.LastFrameBarrierCount;

    public RendererSubsystem(
        RendererOptions options,
        IRhiDevice device,
        IShaderCompiler compiler,
        IContentManager content,
        IDeformationProvider? deformationProvider = null)
    {
        _options = options;
        _device = device;
        _compiler = compiler;
        _content = content;
        _deformationProvider = deformationProvider;
        _renderGraph = new RenderGraph.RenderGraph(device);
        Scene.Camera.ViewportWidth = options.Width;
        Scene.Camera.ViewportHeight = options.Height;
        Array.Fill(_identityBones, Matrix4x4.Identity);
    }

    public void Initialize(IAibouServiceProvider services)
    {
        if (_initialized) return;

        CompileBuiltInPipelines();

        for (int i = 0; i < 3; i++)
        {
            _frameCbSlots[i] = _device.CreateBuffer(new RhiBufferDesc(
                FrameCbStride * MaxInstancesPerFrame,
                RhiBufferUsage.Constant,
                RhiHeapType.Upload,
                DebugName: $"FrameCB_{i}"));

            _currBoneBuffers[i] = _device.CreateBuffer(new RhiBufferDesc(
                (ulong)(MaxBonesPerUpload * 64),
                RhiBufferUsage.ShaderResource,
                RhiHeapType.Upload,
                StructureStrideBytes: 64,
                DebugName: $"CurrBones_{i}"));

            _prevBoneBuffers[i] = _device.CreateBuffer(new RhiBufferDesc(
                (ulong)(MaxBonesPerUpload * 64),
                RhiBufferUsage.ShaderResource,
                RhiHeapType.Upload,
                StructureStrideBytes: 64,
                DebugName: $"PrevBones_{i}"));

            _device.UploadBufferData<Matrix4x4>(_currBoneBuffers[i], _identityBones);
            _device.UploadBufferData<Matrix4x4>(_prevBoneBuffers[i], _identityBones);
        }

        _renderGraph.AddPass(new ShadowMapPass(_options.ShadowMapSize));
        _renderGraph.AddPass(new MainGeometryPass(_options.Width, _options.Height));
        _renderGraph.AddPass(new PostProcessPass());

        // Discover externally registered custom passes (middleware / game passes)
        foreach (var customPass in services.GetServices<IRenderPass>())
        {
            _renderGraph.AddPass(customPass);
        }

        _initialized = true;
    }

    private void CompileBuiltInPipelines()
    {
        var vertexLayout = new RhiVertexElement[]
        {
            new("POSITION", 0, RhiVertexFormat.Float3, 0),
            new("NORMAL", 0, RhiVertexFormat.Float3, 12),
            new("TEXCOORD", 0, RhiVertexFormat.Float2, 24),
            new("TANGENT", 0, RhiVertexFormat.Float4, 32),
            new("BLENDINDICES", 0, RhiVertexFormat.UInt4, 48),
            new("BLENDWEIGHT", 0, RhiVertexFormat.Float4, 64)
        };

        var mainVs = _compiler.Compile(new ShaderCompileRequest("AibouMainVS", BuiltInShaders.MainSceneHlsl, "MainVS", ShaderStage.Vertex));
        var mainPs = _compiler.Compile(new ShaderCompileRequest("AibouMainPS", BuiltInShaders.MainSceneHlsl, "MainPS", ShaderStage.Pixel));
        var shadowVs = _compiler.Compile(new ShaderCompileRequest("AibouShadowVS", BuiltInShaders.MainSceneHlsl, "ShadowVS", ShaderStage.Vertex));
        var postVs = _compiler.Compile(new ShaderCompileRequest("AibouPostVS", BuiltInShaders.PostProcessHlsl, "PostVS", ShaderStage.Vertex));
        var postPs = _compiler.Compile(new ShaderCompileRequest("AibouPostPS", BuiltInShaders.PostProcessHlsl, "PostPS", ShaderStage.Pixel));

        _mainPipeline = _device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = mainVs.Bytecode,
            PixelShaderBytecode = mainPs.Bytecode,
            VertexLayout = vertexLayout,
            ColorTargetFormats = [RhiFormat.R16G16B16A16_Float, RhiFormat.R16G16_Float],
            DepthTargetFormat = RhiFormat.D32_Float,
            CullMode = RhiCullMode.None,
            DepthMode = RhiDepthMode.ReadWriteLessEqual,
            DebugName = "MainPbrMToonPSO"
        });

        _shadowPipeline = _device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = shadowVs.Bytecode,
            PixelShaderBytecode = ReadOnlyMemory<byte>.Empty,
            VertexLayout = vertexLayout,
            ColorTargetFormats = [],
            DepthTargetFormat = RhiFormat.D32_Float,
            CullMode = RhiCullMode.Back,
            DepthMode = RhiDepthMode.ReadWriteLessEqual,
            DebugName = "ShadowDepthPSO"
        });

        _postPipeline = _device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = postVs.Bytecode,
            PixelShaderBytecode = postPs.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [RhiFormat.R8G8B8A8_UNorm],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            DebugName = "PostProcessAcesPSO"
        });
    }

    public void Tick(FrameContext context)
    {
        if (!_initialized) return;
        DrawCallsLastFrame = 0;

        // Drain any newly loaded meshes from ContentManager upload queue (bounded per frame)
        int uploadsThisFrame = 0;
        while (uploadsThisFrame < 4 && _content.TryDequeueUpload(out var ticket))
        {
            if (ticket.AssetKind == "Mesh" && _content.TryGetMesh(new AssetHandle<AibouMesh>(ticket.AssetId), out var mesh) && mesh is not null)
            {
                EnsureMeshUploaded(ticket.AssetId, mesh);
                uploadsThisFrame++;
            }
        }

        Scene.Camera.UpdateMatrices(context.FrameIndex, _options.EnableTemporalJitter);

        _device.BeginFrame();
        var cmd = _device.AcquireCommandList(RhiQueueType.Graphics);

        _renderGraph.BeginFrame();
        var backBuffer = _device.GetBackBufferTexture();
        _renderGraph.ImportExternalTexture(
            "BackBuffer",
            backBuffer,
            _device.HasSwapChain ? RhiResourceState.Present : RhiResourceState.RenderTarget);

        _renderGraph.CompileAndExecute(cmd, Scene, this, context.FrameIndex, context.TotalTimeSeconds);

        _device.Submit(cmd);
        _device.EndFrame();
        _device.Present(vsync: _device.HasSwapChain);
    }

    private bool EnsureMeshUploaded(uint meshId, AibouMesh mesh)
    {
        if (_meshCache.TryGetValue(meshId, out var existing) && existing.Uploaded)
            return true;

        var vb = _device.CreateBuffer(new RhiBufferDesc(
            (ulong)(mesh.Vertices.Length * Unsafe.SizeOf<AibouVertex>()),
            RhiBufferUsage.Vertex | RhiBufferUsage.CopyDst,
            RhiHeapType.Default,
            DebugName: $"VB_{mesh.Name}"));
        _device.UploadBufferData<AibouVertex>(vb, mesh.Vertices);

        var ib = _device.CreateBuffer(new RhiBufferDesc(
            (ulong)(mesh.Indices.Length * sizeof(uint)),
            RhiBufferUsage.Index | RhiBufferUsage.CopyDst,
            RhiHeapType.Default,
            DebugName: $"IB_{mesh.Name}"));
        _device.UploadBufferData<uint>(ib, mesh.Indices);

        _meshCache[meshId] = new GpuMeshRecord
        {
            VertexBuffer = vb,
            IndexBuffer = ib,
            VertexCount = (uint)mesh.Vertices.Length,
            IndexCount = (uint)mesh.Indices.Length,
            Uploaded = true
        };
        return true;
    }

    internal void ExecuteSceneDraws(RenderGraphContext ctx, bool shadowOnly)
    {
        var cmd = ctx.CommandList;
        cmd.SetPipeline(shadowOnly ? _shadowPipeline : _mainPipeline);

        int slot = (int)(ctx.FrameIndex % 3UL);
        var frameCb = _frameCbSlots[slot];
        var currBoneBuf = _currBoneBuffers[slot];
        var prevBoneBuf = _prevBoneBuffers[slot];

        var instances = ctx.Scene.GetInstancesSpan();
        int drawIdx = 0;

        for (int i = 0; i < instances.Length && drawIdx < MaxInstancesPerFrame; i++)
        {
            ref var inst = ref instances[i];
            if (!inst.Active) continue;
            if (!_content.TryGetMesh(inst.Mesh, out var mesh) || mesh is null) continue;
            if (!_content.TryGetMaterial(inst.Material, out var mat) || mat is null) continue;

            if (!_meshCache.TryGetValue(inst.Mesh.Id, out var gpuMesh))
            {
                EnsureMeshUploaded(inst.Mesh.Id, mesh);
                gpuMesh = _meshCache[inst.Mesh.Id];
            }

            int lodIdx = RenderScene.SelectLod(mesh, inst.WorldMatrix, ctx.Scene.Camera, inst.LodBias);
            inst.LastSelectedLod = lodIdx;
            var lod = mesh.Lods[lodIdx];

            uint boneCount = 0;
            float morph0 = 0f;
            if (inst.Deformation.IsValid && _deformationProvider is not null &&
                _deformationProvider.TryGetDeformation(inst.Deformation, out var defData))
            {
                boneCount = (uint)System.Math.Min(defData.CurrentBoneMatrices.Length, MaxBonesPerUpload);
                if (boneCount > 0)
                {
                    _device.UploadBufferData(currBoneBuf, defData.CurrentBoneMatrices[..(int)boneCount]);
                    _device.UploadBufferData(prevBoneBuf, defData.PreviousBoneMatrices[..(int)boneCount]);
                }
                if (!defData.CurrentMorphWeights.IsEmpty)
                {
                    morph0 = defData.CurrentMorphWeights[0];
                }
            }

            var fcb = new FrameConstantBlock
            {
                ViewProj = Matrix4x4.Transpose(ctx.Scene.Camera.ViewProjectionMatrix),
                PrevViewProj = Matrix4x4.Transpose(ctx.Scene.Camera.PreviousViewProjectionMatrix),
                LightViewProj = Matrix4x4.Transpose(ctx.Scene.SunLight.LightViewProjection),
                World = Matrix4x4.Transpose(inst.WorldMatrix),
                PrevWorld = Matrix4x4.Transpose(inst.PreviousWorldMatrix),
                CameraPos = new Vector4(ctx.Scene.Camera.Position, 1f),
                LightDir = new Vector4(ctx.Scene.SunLight.Direction, 0f),
                LightColor = new Vector4(ctx.Scene.SunLight.Color, ctx.Scene.SunLight.Intensity)
            };

            ulong cbOffset = (ulong)drawIdx * FrameCbStride;
            _device.UploadBufferData(frameCb, MemoryMarshal.CreateReadOnlySpan(ref fcb, 1), cbOffset);

            uint baseTexBindless = uint.MaxValue;
            if (!shadowOnly && mat.BaseColorTexture.IsValid)
            {
                if (!_textureCache.TryGetValue(mat.BaseColorTexture.Id, out var gpuTex))
                {
                    if (_content.TryGetTexture(mat.BaseColorTexture, out var cpuTex) && cpuTex is not null && cpuTex.Width > 0 && cpuTex.Height > 0)
                    {
                        gpuTex = _device.CreateTexture(new RhiTextureDesc(
                            cpuTex.Width, cpuTex.Height,
                            RhiFormat.R8G8B8A8_UNorm,
                            RhiTextureUsage.ShaderResource | RhiTextureUsage.CopyDst,
                            DebugName: cpuTex.Name));
                        _device.UploadTexture2D(gpuTex, cpuTex.RgbaPixels, cpuTex.Width, cpuTex.Height);
                        _textureCache[mat.BaseColorTexture.Id] = gpuTex;
                    }
                }
                if (gpuTex.IsValid)
                {
                    baseTexBindless = _device.GetBindlessIndex(gpuTex).Index;
                }
            }

            var rc = new DrawRootConstants
            {
                BaseColor = mat.BaseColorFactor,
                ShadeColor = mat.MToonShadeColor,
                MaterialParams = new Vector4(
                    mat.ShadingModel == MaterialShadingModel.MToon ? 1f : 0f,
                    mat.MetallicFactor,
                    mat.RoughnessFactor,
                    mat.MToonShadingShift),
                MToonParams = new Vector4(mat.MToonShadingToony, mat.MToonRimFresnelPower, morph0, boneCount),
                RimColor = new Vector4(mat.MToonRimColor, mat.AlphaCutoff),
                BaseColorTexIdx = baseTexBindless
            };

            MemoryMarshal.Cast<DrawRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);

            cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 24));
            cmd.SetConstantBuffer(1, frameCb, cbOffset);
            cmd.SetShaderResourceBuffer(2, currBoneBuf);
            cmd.SetShaderResourceBuffer(3, prevBoneBuf);
            cmd.SetVertexBuffer(0, gpuMesh.VertexBuffer, (uint)Unsafe.SizeOf<AibouVertex>());
            cmd.SetIndexBuffer(gpuMesh.IndexBuffer, RhiFormat.R32_UInt);
            cmd.DrawIndexedInstanced(lod.IndexCount, 1, lod.IndexOffset, 0, 0);

            drawIdx++;
            DrawCallsLastFrame++;
        }
    }

    internal void ExecutePostProcess(RenderGraphContext ctx, RhiTextureHandle hdrTarget, RhiTextureHandle backBuffer)
    {
        var cmd = ctx.CommandList;
        _mrtScratch[0] = backBuffer;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RhiViewport(0, 0, _options.Width, _options.Height));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)_options.Width, (int)_options.Height));
        cmd.SetPipeline(_postPipeline);

        uint hdrBindless = _device.GetBindlessIndex(hdrTarget).Index;
        _rootConstScratch[0] = hdrBindless;
        _rootConstScratch[1] = BitConverter.SingleToUInt32Bits(1.15f); // Exposure
        _rootConstScratch[2] = BitConverter.SingleToUInt32Bits(0.35f); // Vignette
        _rootConstScratch[3] = BitConverter.SingleToUInt32Bits((float)ctx.TotalTimeSeconds);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, 4));
        cmd.DrawInstanced(3);
        DrawCallsLastFrame++;
    }

    internal void SetMainRenderTargets(IRhiCommandList cmd, RhiTextureHandle hdrColor, RhiTextureHandle motionVectors, RhiTextureHandle depth)
    {
        _mrtScratch[0] = hdrColor;
        _mrtScratch[1] = motionVectors;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 2), depth);
    }

    public void Shutdown()
    {
        _device.WaitIdle();
    }

    public void Dispose()
    {
        _device.WaitIdle();
        _renderGraph.Dispose();
        foreach (var kv in _meshCache)
        {
            _device.DestroyBuffer(kv.Value.VertexBuffer);
            _device.DestroyBuffer(kv.Value.IndexBuffer);
        }
        _meshCache.Clear();
        foreach (var kv in _textureCache)
        {
            _device.DestroyTexture(kv.Value);
        }
        _textureCache.Clear();
        for (int i = 0; i < 3; i++)
        {
            if (_frameCbSlots[i].IsValid) _device.DestroyBuffer(_frameCbSlots[i]);
            if (_currBoneBuffers[i].IsValid) _device.DestroyBuffer(_currBoneBuffers[i]);
            if (_prevBoneBuffers[i].IsValid) _device.DestroyBuffer(_prevBoneBuffers[i]);
        }
        if (_shadowPipeline.IsValid) _device.DestroyPipeline(_shadowPipeline);
        if (_mainPipeline.IsValid) _device.DestroyPipeline(_mainPipeline);
        if (_postPipeline.IsValid) _device.DestroyPipeline(_postPipeline);
    }

    private sealed class ShadowMapPass(uint size) : IRenderPass
    {
        private RenderGraphResourceId _shadowDepth;
        public string Name => "ShadowMapPass";
        public RenderPassStage Stage => RenderPassStage.Shadow;

        public void Setup(RenderGraphBuilder builder)
        {
            _shadowDepth = builder.DeclareTransientTexture("ShadowMap", new RhiTextureDesc(
                size, size, RhiFormat.D32_Float, RhiTextureUsage.DepthStencil, DebugName: "ShadowMap"));
            builder.UseTexture(_shadowDepth, RhiResourceState.DepthWrite);
        }

        public void Execute(RenderGraphContext ctx)
        {
            var depth = ctx.GetTexture(_shadowDepth);
            ctx.CommandList.SetRenderTargets(ReadOnlySpan<RhiTextureHandle>.Empty, depth);
            ctx.CommandList.ClearDepthStencil(depth);
            ctx.CommandList.SetViewport(new RhiViewport(0, 0, size, size));
            ctx.CommandList.SetScissor(new RhiScissorRect(0, 0, (int)size, (int)size));
            ctx.Renderer.ExecuteSceneDraws(ctx, shadowOnly: true);
        }
    }

    private sealed class MainGeometryPass(uint width, uint height) : IRenderPass
    {
        private RenderGraphResourceId _hdrColor;
        private RenderGraphResourceId _motionVectors;
        private RenderGraphResourceId _sceneDepth;
        public string Name => "MainGeometryPass";
        public RenderPassStage Stage => RenderPassStage.Geometry;

        public void Setup(RenderGraphBuilder builder)
        {
            _hdrColor = builder.DeclareTransientTexture("HdrColor", new RhiTextureDesc(
                width, height, RhiFormat.R16G16B16A16_Float, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "HdrColor"));
            _motionVectors = builder.DeclareTransientTexture("MotionVectors", new RhiTextureDesc(
                width, height, RhiFormat.R16G16_Float, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "MotionVectors"));
            _sceneDepth = builder.DeclareTransientTexture("SceneDepth", new RhiTextureDesc(
                width, height, RhiFormat.D32_Float, RhiTextureUsage.DepthStencil, DebugName: "SceneDepth"));

            builder.UseTexture(_hdrColor, RhiResourceState.RenderTarget);
            builder.UseTexture(_motionVectors, RhiResourceState.RenderTarget);
            builder.UseTexture(_sceneDepth, RhiResourceState.DepthWrite);
        }

        public void Execute(RenderGraphContext ctx)
        {
            var hdr = ctx.GetTexture(_hdrColor);
            var mv = ctx.GetTexture(_motionVectors);
            var depth = ctx.GetTexture(_sceneDepth);
            uint w = ctx.Renderer.Options.Width;
            uint h = ctx.Renderer.Options.Height;

            ctx.Renderer.SetMainRenderTargets(ctx.CommandList, hdr, mv, depth);
            ctx.CommandList.ClearRenderTarget(hdr, Color4.CornflowerBlue);
            ctx.CommandList.ClearRenderTarget(mv, Color4.Transparent);
            ctx.CommandList.ClearDepthStencil(depth);
            ctx.CommandList.SetViewport(new RhiViewport(0, 0, w, h));
            ctx.CommandList.SetScissor(new RhiScissorRect(0, 0, (int)w, (int)h));
            ctx.Renderer.ExecuteSceneDraws(ctx, shadowOnly: false);
        }
    }

    private sealed class PostProcessPass : IRenderPass
    {
        private RenderGraphResourceId _hdrColor;
        private RenderGraphResourceId _backBuffer;
        public string Name => "PostProcessPass";
        public RenderPassStage Stage => RenderPassStage.PostProcess;

        public void Setup(RenderGraphBuilder builder)
        {
            _hdrColor = builder.FindTexture("HdrColor");
            _backBuffer = builder.FindTexture("BackBuffer");
            builder.UseTexture(_hdrColor, RhiResourceState.ShaderResource);
            builder.UseTexture(_backBuffer, RhiResourceState.RenderTarget);
        }

        public void Execute(RenderGraphContext ctx)
        {
            ctx.Renderer.ExecutePostProcess(ctx, ctx.GetTexture(_hdrColor), ctx.GetTexture(_backBuffer));
        }
    }
}
