using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering.Passes;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;

namespace Aibou.Rendering;

public sealed class RendererSubsystem : IEngineSubsystem
{
    private const int MaxCachedMeshes = 512;
    private const int MaxBonesPerUpload = 128;
    private const int MaxSkinnedDrawsPerFrame = 64;

    private readonly RendererOptions _options;
    private readonly IRhiDevice _device;
    private readonly IShaderCompiler? _compiler;
    private readonly IContentManager? _content;
    private readonly IDeformationProvider? _deformationProvider;
    private readonly int _maxDrawsPerFrame;

    private readonly RenderGraph.RenderGraph _renderGraph;
    private readonly Dictionary<uint, GpuMeshRecord> _meshCache = new();
    private readonly Dictionary<uint, RhiTextureHandle> _textureCache = new();
    private readonly Matrix4x4[] _identityBones = new Matrix4x4[MaxBonesPerUpload];

    private RhiPipelineHandle _shadowPipeline;
    private RhiPipelineHandle _mainPipeline;
    private RhiPipelineHandle _mainStencilPipeline;
    private RhiPipelineHandle _postPipeline;

    // Triple-buffered upload buffers for per-draw FrameConstants and partitioned bone palettes (zero sync stalls, zero allocs)
    private readonly RhiBufferHandle[] _frameCbSlots = new RhiBufferHandle[3];
    private readonly RhiBufferHandle[] _currBoneBuffers = new RhiBufferHandle[3];
    private readonly RhiBufferHandle[] _prevBoneBuffers = new RhiBufferHandle[3];
    private const ulong FrameCbStride = 1536; // 256-byte aligned >= sizeof(FrameConstantBlock)
    private const ulong BonePaletteStrideBytes = (ulong)(MaxBonesPerUpload * 64);

    private readonly RhiTextureHandle[] _mrtScratch = new RhiTextureHandle[2];
    private readonly uint[] _rootConstScratch = new uint[24];
    private int _frameDrawCursor;
    private int _frameSkinCursor;
    private bool _initialized;

    public string Name => "Aibou.Rendering";
    public int ExecutionOrder => 100;
    public RenderScene Scene { get; }
    public RendererOptions Options => _options;
    public IRhiDevice RhiDevice => _device;
    public int DrawCallsLastFrame { get; private set; }
    public int DrawsDroppedLastFrame { get; private set; }
    public int RenderGraphPassesCount => _renderGraph.PassCount;
    public int RenderGraphBarriersLastFrame => _renderGraph.LastFrameBarrierCount;

    public RendererSubsystem(
        RendererOptions options,
        IRhiDevice device,
        IShaderCompiler? compiler = null,
        IContentManager? content = null,
        IDeformationProvider? deformationProvider = null)
    {
        _options = options;
        _device = device;
        _compiler = compiler ?? (device.BackendName == "WebGPU" ? new PrecompiledWgslShaderCompiler() : null);
        _content = content;
        _deformationProvider = deformationProvider;
        _maxDrawsPerFrame = System.Math.Max(256, options.MaxDrawsPerFrame);
        Scene = new RenderScene(options.MaxSceneInstances);
        _renderGraph = new RenderGraph.RenderGraph(device);
        Scene.Camera.ViewportWidth = options.Width;
        Scene.Camera.ViewportHeight = options.Height;
        Array.Fill(_identityBones, Matrix4x4.Identity);
    }

    public void Initialize(IAibouServiceProvider services)
    {
        if (_initialized) return;

        if (_options.UseDefault3DPasses)
        {
            CompileBuiltInPipelines();

            for (int i = 0; i < 3; i++)
            {
                _frameCbSlots[i] = _device.CreateBuffer(new RhiBufferDesc(
                    FrameCbStride * (ulong)_maxDrawsPerFrame,
                    RhiBufferUsage.Constant,
                    RhiHeapType.Upload,
                    DebugName: $"FrameCB_{i}"));

                _currBoneBuffers[i] = _device.CreateBuffer(new RhiBufferDesc(
                    BonePaletteStrideBytes * MaxSkinnedDrawsPerFrame,
                    RhiBufferUsage.ShaderResource,
                    RhiHeapType.Upload,
                    StructureStrideBytes: 64,
                    DebugName: $"CurrBones_{i}"));

                _prevBoneBuffers[i] = _device.CreateBuffer(new RhiBufferDesc(
                    BonePaletteStrideBytes * MaxSkinnedDrawsPerFrame,
                    RhiBufferUsage.ShaderResource,
                    RhiHeapType.Upload,
                    StructureStrideBytes: 64,
                    DebugName: $"PrevBones_{i}"));

                _device.UploadBufferData<Matrix4x4>(_currBoneBuffers[i], _identityBones);
                _device.UploadBufferData<Matrix4x4>(_prevBoneBuffers[i], _identityBones);
            }

            _renderGraph.AddPass(new ShadowMapPass(_options.ShadowMapSize));
            _renderGraph.AddPass(new MainGeometryPass(_options));
            _renderGraph.AddPass(new PostProcessPass());
        }

        // Discover externally registered custom passes (2D, voxel, or custom 3D passes)
        foreach (var customPass in services.GetServices<IRenderPass>())
        {
            _renderGraph.AddPass(customPass);
        }

        _initialized = true;
    }

    public void Resize(uint width, uint height)
    {
        if (width == 0 || height == 0) return;
        if (width == _options.Width && height == _options.Height) return;

        _options.Width = width;
        _options.Height = height;
        Scene.Camera.ViewportWidth = width;
        Scene.Camera.ViewportHeight = height;
        _renderGraph.ClearTransientPool();
        _device.ResizeSwapChain(width, height);
    }

    public void ReloadShaders(string? customMainHlslSource = null, string? customPostHlslSource = null)
    {
        var oldShadow = _shadowPipeline;
        var oldMain = _mainPipeline;
        var oldMainStencil = _mainStencilPipeline;
        var oldPost = _postPipeline;

        CompileBuiltInPipelines(customMainHlslSource, customPostHlslSource);

        if (oldShadow.IsValid) _device.DestroyPipeline(oldShadow);
        if (oldMain.IsValid) _device.DestroyPipeline(oldMain);
        if (oldMainStencil.IsValid) _device.DestroyPipeline(oldMainStencil);
        if (oldPost.IsValid) _device.DestroyPipeline(oldPost);
    }

    private void CompileBuiltInPipelines(string? customMainHlsl = null, string? customPostHlsl = null)
    {
        string mainSrc = customMainHlsl ?? BuiltInShaders.MainSceneHlsl;
        string postSrc = customPostHlsl ?? BuiltInShaders.PostProcessHlsl;
        var vertexLayout = new RhiVertexElement[]
        {
            new("POSITION", 0, RhiVertexFormat.Float3, 0),
            new("NORMAL", 0, RhiVertexFormat.Float3, 12),
            new("TEXCOORD", 0, RhiVertexFormat.Float2, 24),
            new("TANGENT", 0, RhiVertexFormat.Float4, 32),
            new("BLENDINDICES", 0, RhiVertexFormat.UInt4, 48),
            new("BLENDWEIGHT", 0, RhiVertexFormat.Float4, 64)
        };

        if (_compiler is null)
            throw new InvalidOperationException("IShaderCompiler is required when UseDefault3DPasses is enabled.");

        var mainVs = _compiler.Compile(new ShaderCompileRequest("AibouMainVS", mainSrc, "MainVS", ShaderStage.Vertex));
        var mainPs = _compiler.Compile(new ShaderCompileRequest("AibouMainPS", mainSrc, "MainPS", ShaderStage.Pixel));
        var shadowVs = _compiler.Compile(new ShaderCompileRequest("AibouShadowVS", mainSrc, "ShadowVS", ShaderStage.Vertex));
        var postVs = _compiler.Compile(new ShaderCompileRequest("AibouPostVS", postSrc, "PostVS", ShaderStage.Vertex));
        var postPs = _compiler.Compile(new ShaderCompileRequest("AibouPostPS", postSrc, "PostPS", ShaderStage.Pixel));

        _mainPipeline = _device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = mainVs.Bytecode,
            PixelShaderBytecode = mainPs.Bytecode,
            VertexLayout = vertexLayout,
            ColorTargetFormats = [RhiFormat.R16G16B16A16_Float, RhiFormat.R16G16_Float],
            DepthTargetFormat = RhiFormat.D24_UNorm_S8_UInt,
            CullMode = RhiCullMode.None,
            DepthMode = RhiDepthMode.ReadWriteLessEqual,
            Stencil = RhiStencilDesc.Disabled,
            VertexEntryPoint = "MainVS",
            PixelEntryPoint = "MainPS",
            DebugName = "MainPbrMToonPSO"
        });

        _mainStencilPipeline = _device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = mainVs.Bytecode,
            PixelShaderBytecode = mainPs.Bytecode,
            VertexLayout = vertexLayout,
            ColorTargetFormats = [RhiFormat.R16G16B16A16_Float, RhiFormat.R16G16_Float],
            DepthTargetFormat = RhiFormat.D24_UNorm_S8_UInt,
            CullMode = RhiCullMode.None,
            DepthMode = RhiDepthMode.ReadWriteLessEqual,
            Stencil = new RhiStencilDesc
            {
                Enabled = true,
                ReadMask = 0xFF,
                WriteMask = 0x00,
                Compare = RhiCompareFunc.Equal,
                PassOp = RhiStencilOp.Keep,
                FailOp = RhiStencilOp.Keep,
                DepthFailOp = RhiStencilOp.Keep
            },
            VertexEntryPoint = "MainVS",
            PixelEntryPoint = "MainPS",
            DebugName = "MainPbrMToonStencilPSO"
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
            VertexEntryPoint = "ShadowVS",
            PixelEntryPoint = string.Empty,
            DebugName = "ShadowDepthPSO"
        });

        _postPipeline = _device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = postVs.Bytecode,
            PixelShaderBytecode = postPs.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [_device.BackBufferFormat],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            VertexEntryPoint = "PostVS",
            PixelEntryPoint = "PostPS",
            DebugName = "PostProcessAcesPSO"
        });
    }

    public void Tick(FrameContext context)
    {
        if (!_initialized) return;
        DrawCallsLastFrame = 0;
        DrawsDroppedLastFrame = 0;
        _frameDrawCursor = 0;
        _frameSkinCursor = 0;

        // Drain any newly loaded meshes from ContentManager upload queue (bounded per frame)
        if (_content is not null)
        {
            int uploadsThisFrame = 0;
            while (uploadsThisFrame < 4 && _content.TryDequeueUpload(out var ticket))
            {
                if (ticket.AssetKind == "Mesh" && _content.TryGetMesh(new AssetHandle<AibouMesh>(ticket.AssetId), out var mesh) && mesh is not null)
                {
                    EnsureMeshUploaded(ticket.AssetId, mesh);
                    uploadsThisFrame++;
                }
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
        var view = RenderView.FromCamera(in ctx.Scene.Camera);
        ExecuteViewDraws(ctx, in view, viewBit: uint.MaxValue, shadowOnly: shadowOnly);
    }

    internal void ExecuteViewDraws(RenderGraphContext ctx, in RenderView view, uint viewBit, bool shadowOnly)
    {
        var cmd = ctx.CommandList;
        bool useStencil = !shadowOnly && (view.Flags & RenderViewFlags.StencilTestEqual) != 0;
        cmd.SetPipeline(shadowOnly ? _shadowPipeline : (useStencil ? _mainStencilPipeline : _mainPipeline));
        if (useStencil)
        {
            cmd.SetStencilReference(view.StencilRef);
        }

        int slot = (int)(ctx.FrameIndex % 3UL);
        var frameCb = _frameCbSlots[slot];
        var currBoneBuf = _currBoneBuffers[slot];
        var prevBoneBuf = _prevBoneBuffers[slot];

        var instances = ctx.Scene.GetInstancesSpan();

        if (_content is null) return;

        uint cullMask = view.CullMask == 0 ? uint.MaxValue : view.CullMask;
        bool noMotion = (view.Flags & RenderViewFlags.NoMotionVectors) != 0;

        for (int i = 0; i < instances.Length; i++)
        {
            ref var inst = ref instances[i];
            if (!inst.Active) continue;
            if (!shadowOnly && ((inst.ViewMask & viewBit) == 0 || (inst.ViewMask & cullMask) == 0)) continue;
            if (!_content.TryGetMesh(inst.Mesh, out var mesh) || mesh is null) continue;
            if (!_content.TryGetMaterial(inst.Material, out var mat) || mat is null) continue;

            if (_frameDrawCursor >= _maxDrawsPerFrame)
            {
                DrawsDroppedLastFrame++;
                continue;
            }

            if (!_meshCache.TryGetValue(inst.Mesh.Id, out var gpuMesh))
            {
                EnsureMeshUploaded(inst.Mesh.Id, mesh);
                gpuMesh = _meshCache[inst.Mesh.Id];
            }

            uint indexStart = 0;
            uint indexCount = (uint)mesh.Indices.Length;
            if (mesh.Lods.Length > 0)
            {
                int lodIdx = RenderScene.SelectLod(mesh, inst.WorldMatrix, ctx.Scene.Camera, inst.LodBias);
                inst.LastSelectedLod = lodIdx;
                var lod = mesh.Lods[lodIdx];
                indexStart = lod.IndexOffset;
                indexCount = lod.IndexCount;
            }

            uint boneCount = 0;
            float morph0 = 0f;
            ulong boneByteOffset = 0;
            if (inst.Deformation.IsValid && _deformationProvider is not null &&
                _deformationProvider.TryGetDeformation(inst.Deformation, out var defData))
            {
                boneCount = (uint)System.Math.Min(defData.CurrentBoneMatrices.Length, MaxBonesPerUpload);
                if (boneCount > 0)
                {
                    int skinSlot = _frameSkinCursor < MaxSkinnedDrawsPerFrame
                        ? _frameSkinCursor++
                        : (MaxSkinnedDrawsPerFrame - 1);
                    boneByteOffset = (ulong)skinSlot * BonePaletteStrideBytes;
                    _device.UploadBufferData(currBoneBuf, defData.CurrentBoneMatrices[..(int)boneCount], boneByteOffset);
                    _device.UploadBufferData(prevBoneBuf, defData.PreviousBoneMatrices[..(int)boneCount], boneByteOffset);
                }
                if (!defData.CurrentMorphWeights.IsEmpty)
                {
                    morph0 = defData.CurrentMorphWeights[0];
                }
            }

            var fcb = new FrameConstantBlock
            {
                ViewProj = Matrix4x4.Transpose(view.ViewProj),
                PrevViewProj = Matrix4x4.Transpose(view.PrevViewProj),
                LightViewProj = Matrix4x4.Transpose(ctx.Scene.SunLight.LightViewProjection),
                World = Matrix4x4.Transpose(inst.WorldMatrix),
                PrevWorld = Matrix4x4.Transpose(inst.PreviousWorldMatrix),
                CameraPos = new Vector4(view.Position, 1f),
                LightDir = new Vector4(ctx.Scene.SunLight.Direction, 0f),
                LightColor = new Vector4(ctx.Scene.SunLight.Color, ctx.Scene.SunLight.Intensity)
            };

            int localLightTotal = 0;
            if (!shadowOnly)
            {
                int ptCount = System.Math.Min(ctx.Scene.PointLightCount, RenderScene.MaxLocalLights);
                for (int p = 0; p < ptCount && localLightTotal < RenderScene.MaxLocalLights; p++)
                {
                    ref readonly var pl = ref ctx.Scene.PointLights[p];
                    fcb.LocalLights[localLightTotal++] = new LocalLightGpuData
                    {
                        PositionAndRange = new Vector4(pl.Position, pl.Range),
                        ColorAndIntensity = new Vector4(pl.Color, pl.Intensity),
                        DirectionAndType = Vector4.Zero,
                        SpotAngles = Vector4.Zero
                    };
                }

                int spCount = System.Math.Min(ctx.Scene.SpotLightCount, RenderScene.MaxLocalLights);
                for (int s = 0; s < spCount && localLightTotal < RenderScene.MaxLocalLights; s++)
                {
                    ref readonly var sl = ref ctx.Scene.SpotLights[s];
                    fcb.LocalLights[localLightTotal++] = new LocalLightGpuData
                    {
                        PositionAndRange = new Vector4(sl.Position, sl.Range),
                        ColorAndIntensity = new Vector4(sl.Color, sl.Intensity),
                        DirectionAndType = new Vector4(sl.Direction, 1f),
                        SpotAngles = new Vector4(sl.InnerCosAngle, sl.OuterCosAngle, 0f, 0f)
                    };
                }
            }
            fcb.LocalLightCounts = new Vector4(localLightTotal, noMotion ? 1f : 0f, 0f, 0f);

            int drawSlot = _frameDrawCursor++;
            ulong cbOffset = (ulong)drawSlot * FrameCbStride;
            _device.UploadBufferData(frameCb, MemoryMarshal.CreateReadOnlySpan(ref fcb, 1), cbOffset);

            uint baseTexBindless = uint.MaxValue;
            RhiTextureHandle boundTex = RhiTextureHandle.Invalid;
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
                    boundTex = gpuTex;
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
            cmd.SetShaderResourceBuffer(2, currBoneBuf, boneByteOffset);
            cmd.SetShaderResourceBuffer(3, prevBoneBuf, boneByteOffset);
            if (!shadowOnly)
            {
                cmd.SetTexture(0, boundTex);
            }
            cmd.SetVertexBuffer(0, gpuMesh.VertexBuffer, (uint)Unsafe.SizeOf<AibouVertex>());
            cmd.SetIndexBuffer(gpuMesh.IndexBuffer, RhiFormat.R32_UInt);
            cmd.DrawIndexedInstanced(indexCount, 1, indexStart, 0, 0);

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
        cmd.SetTexture(0, hdrTarget);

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
        if (_mainStencilPipeline.IsValid) _device.DestroyPipeline(_mainStencilPipeline);
        if (_postPipeline.IsValid) _device.DestroyPipeline(_postPipeline);
    }
}
