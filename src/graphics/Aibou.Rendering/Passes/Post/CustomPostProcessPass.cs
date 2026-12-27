using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Aibou.Rendering.Materials;
using Aibou.Rendering.PostProcess;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.Shaders.Graph;

namespace Aibou.Rendering.Passes;

/// <summary>Executes programmable full-screen material graphs at one post-process stage.</summary>
internal sealed class CustomPostProcessPass(RendererOptions options, RenderScene scene,
    PostProcessStage stage, RHIFormat outputFormat) : IRenderPass, IManagedPipelinePass
{
    private readonly string _name = $"CustomPostProcessPass.{stage}";
    private readonly string _scratchName = stage switch
    {
        PostProcessStage.BeforeTemporal => "CustomPostBeforeTemporal_Scratch",
        PostProcessStage.BeforeTonemapping => "CustomPostBeforeTonemapping_Scratch",
        _ => "CustomPostAfterTonemapping_Scratch"
    };
    private readonly Dictionary<(ushort ShaderId, ulong GraphContentHash, RHIFormat Format), RHIPipelineHandle> _pipelines = [];
    private readonly RHITextureHandle[] _targetScratch = new RHITextureHandle[1];
    private readonly uint[] _constantScratch = new uint[20];
    private IRHIDevice? _device;
    private RenderGraphResourceId _source;
    private RenderGraphResourceId _depthSource;
    private RenderGraphResourceId _target;
    private RenderGraphResourceId _scratch;
    private int _activeCount;
    private RHIFormat _format;
    private RHIFormat _outputFormat = outputFormat;
    private RHIDisplayOutputMode _actualOutputMode = RHIDisplayOutputMode.SdrSrgb;

    public string Name => _name;
    public RenderPassStage Stage => RenderPassStage.PostProcess;
    public RenderPassScope Scope => RenderPassScope.PerView;
    public int Order => stage switch
    {
        PostProcessStage.BeforeTemporal => -55,
        PostProcessStage.BeforeTonemapping => -5,
        _ => 0
    };

    public void Setup(RenderGraphBuilder builder)
    {
        _activeCount = CountActiveMaterials(scene.PostProcessMaterials, stage);
        if (_activeCount == 0)
        {
            return;
        }

        _depthSource = builder.FindTexture("SceneDepthCopy");

        if (stage == PostProcessStage.BeforeTemporal)
        {
            _source = builder.FindTexture("SsrColor");
            if (!_source.IsValid)
            {
                _source = builder.FindTexture("HdrColor");
            }

            _format = RHIFormat.R16G16B16A16_Float;
        }
        else if (stage == PostProcessStage.BeforeTonemapping)
        {
            _source = PostProcessPass.FindHdrColor(builder, includeRetro: true);
            _format = RHIFormat.R16G16B16A16_Float;
        }
        else
        {
            string sourceName = options.UseSpatialAaPass ? "LdrTarget"
                : options.UseInternalResolution && !options.UseTemporalUpscaling ? "PostTarget"
                : "PostToneMapped";
            _source = builder.FindTexture(sourceName);
            _format = options.UseSpatialAaPass || options.UseInternalResolution && !options.UseTemporalUpscaling
                ? _actualOutputMode == RHIDisplayOutputMode.SdrSrgb
                    ? RHIFormat.R8G8B8A8_UNorm
                    : RHIFormat.R16G16B16A16_Float
                : _outputFormat;
            _target = options.UseSpatialAaPass || options.UseInternalResolution && !options.UseTemporalUpscaling
                ? builder.DeclareTransientTexture("CustomPostAfterTonemapping", CreateTargetDesc("CustomPostAfterTonemapping", builder.PostWidth, builder.PostHeight))
                : builder.FindTexture("BackBuffer");
        }

        string targetName = stage switch
        {
            PostProcessStage.BeforeTemporal => "CustomPostBeforeTemporal",
            PostProcessStage.BeforeTonemapping => "CustomPostBeforeTonemapping",
            _ => "CustomPostAfterTonemapping"
        };
        if (stage != PostProcessStage.AfterTonemapping)
        {
            _target = builder.DeclareTransientTexture(targetName, CreateTargetDesc(targetName, builder.PostWidth, builder.PostHeight));
        }

        _scratch = builder.DeclareTransientTexture(_scratchName, CreateTargetDesc(_scratchName, builder.PostWidth, builder.PostHeight));
        builder.UseTexture(_source, RHIResourceState.ShaderResource);
        if (_depthSource.IsValid)
        {
            builder.UseTexture(_depthSource, RHIResourceState.ShaderResource);
        }

        builder.UseTexture(_target, RHIResourceState.RenderTarget);
        builder.UseTexture(_scratch, RHIResourceState.RenderTarget);
    }

    public void Execute(RenderGraphContext ctx)
    {
        if (_activeCount == 0)
        {
            return;
        }

        RHITextureHandle source = ctx.GetTexture(_source);
        RHITextureHandle output = ctx.GetTexture(_target);
        RHITextureHandle scratch = ctx.GetTexture(_scratch);
        int ordinal = 0;
        bool outputIsShaderResource = false;
        bool scratchIsShaderResource = false;
        for (int i = 0; i < scene.PostProcessMaterials.Count; i++)
        {
            PostProcessMaterialEntry entry = scene.PostProcessMaterials[i];
            if (!IsActive(entry, stage))
            {
                continue;
            }

            ShaderGraph graph = entry.Material.Template.Shader.Graph!;
            ShaderGraphCompilation compilation = entry.Material.Template.Shader.GraphCompilation!;

            bool outputIsTarget = ((_activeCount & 1) != 0) == ((ordinal & 1) == 0);
            RHITextureHandle target = outputIsTarget ? output : scratch;
            RHIPipelineHandle pipeline = GetPipeline(ctx.Renderer, entry.Material.Template.Shader.Id,
                graph, compilation, _format);
            bool targetIsShaderResource = outputIsTarget ? outputIsShaderResource : scratchIsShaderResource;
            DrawFullscreen(ctx, entry.Material, entry.Weight, source, target, pipeline, targetIsShaderResource);
            source = target;
            if (outputIsTarget)
            {
                outputIsShaderResource = true;
            }
            else
            {
                scratchIsShaderResource = true;
            }

            ordinal++;
        }

        if (outputIsShaderResource)
        {
            Transition(ctx.CommandList, output, RHIResourceState.ShaderResource, RHIResourceState.RenderTarget);
        }

        if (scratchIsShaderResource)
        {
            Transition(ctx.CommandList, scratch, RHIResourceState.ShaderResource, RHIResourceState.RenderTarget);
        }
    }

    public void Initialize(RendererSubsystem renderer)
    {
        _device = renderer.RHIDevice;
        _outputFormat = renderer.RHIDevice.BackBufferFormat;
        _actualOutputMode = renderer.RHIDevice.ActualDisplayOutputMode;
    }

    public void Dispose()
    {
        if (_device is not { } device)
        {
            return;
        }

        foreach (RHIPipelineHandle pipeline in _pipelines.Values)
        {
            if (pipeline.IsValid)
            {
                device.DestroyPipeline(pipeline);
            }
        }

        _pipelines.Clear();
        _device = null;
    }

    private RHITextureDesc CreateTargetDesc(string debugName, uint width, uint height) =>
        new(width, height, _format,
            RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource, DebugName: debugName);

    private RHIPipelineHandle GetPipeline(RendererSubsystem renderer, ushort shaderId, ShaderGraph graph,
        ShaderGraphCompilation compilation, RHIFormat format)
    {
        var key = (shaderId, graph.ContentHash, format);
        if (_pipelines.TryGetValue(key, out RHIPipelineHandle existing))
        {
            return existing;
        }

        var oldKey = default((ushort ShaderId, ulong GraphContentHash, RHIFormat Format));
        bool hasOldPipeline = false;
        foreach (var candidate in _pipelines.Keys)
        {
            if (candidate.ShaderId != shaderId || candidate.Format != format)
            {
                continue;
            }

            oldKey = candidate;
            hasOldPipeline = true;
            break;
        }
        if (hasOldPipeline)
        {
            RHIPipelineHandle replaced = _pipelines[oldKey];
            _pipelines.Remove(oldKey);
            if (replaced.IsValid)
            {
                _device?.DestroyPipeline(replaced);
            }
        }

        IShaderCompiler compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required for post-process graph materials.");
        (string hlsl, string wgsl) = BuildSources(compilation);
        string shaderName = "CustomPost_" + graph.ContentHash.ToString("X16", CultureInfo.InvariantCulture);
        ShaderCompileResult vs = compiler.Compile(new ShaderCompileRequest(shaderName + "VS",
            BuiltInShaders.SelectSource(renderer.RHIDevice, hlsl, wgsl), "CustomPostVS", ShaderStage.Vertex));
        ShaderCompileResult ps = compiler.Compile(new ShaderCompileRequest(shaderName + "PS",
            BuiltInShaders.SelectSource(renderer.RHIDevice, hlsl, wgsl), "CustomPostPS", ShaderStage.Pixel));
        RHIPipelineHandle pipeline = renderer.RHIDevice.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = vs.Bytecode,
            PixelShaderBytecode = ps.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [format],
            DepthMode = RHIDepthMode.Disabled,
            CullMode = RHICullMode.None,
            BindingModel = RHIBindingModel.Post,
            VertexEntryPoint = "CustomPostVS",
            PixelEntryPoint = "CustomPostPS",
            DebugName = shaderName
        });
        _pipelines.Add(key, pipeline);
        return pipeline;
    }

    private static (string Hlsl, string Wgsl) BuildSources(ShaderGraphCompilation compilation) =>
        ShaderGraphCompiler.BuildPostProcessPassSources(compilation);

    private void DrawFullscreen(RenderGraphContext ctx, MaterialInstance material, float weight,
        RHITextureHandle source, RHITextureHandle target, RHIPipelineHandle pipeline, bool targetIsShaderResource)
    {
        var commandList = ctx.CommandList;
        if (targetIsShaderResource)
        {
            Transition(commandList, target, RHIResourceState.ShaderResource, RHIResourceState.RenderTarget);
        }

        _targetScratch[0] = target;
        commandList.SetRenderTargets(_targetScratch);
        commandList.SetViewport(new RHIViewport(0, 0, ctx.PostWidth, ctx.PostHeight));
        commandList.SetScissor(new RHIScissorRect(0, 0, (int)ctx.PostWidth, (int)ctx.PostHeight));
        commandList.SetPipeline(pipeline);
        commandList.SetTexture(0, source);
        RHITextureHandle depthSource = _depthSource.IsValid ? ctx.GetTexture(_depthSource) : source;
        commandList.SetTexture(1, depthSource);
        MemoryMarshal.Cast<MaterialCustomArray, uint>(
            MemoryMarshal.CreateReadOnlySpan(ref material.CustomData, 1)).CopyTo(_constantScratch);
        _constantScratch[16] = BitConverter.SingleToUInt32Bits(weight);
        _constantScratch[17] = ctx.Renderer.RHIDevice.GetBindlessIndex(source).Index;
        _constantScratch[18] = ctx.Renderer.RHIDevice.GetBindlessIndex(depthSource).Index;
        _constantScratch[19] = 0;
        commandList.SetRootConstants(0, _constantScratch);
        commandList.DrawInstanced(3);
        Transition(commandList, target, RHIResourceState.RenderTarget, RHIResourceState.ShaderResource);
        ctx.Renderer.IncrementDrawCalls();
    }

    private static void Transition(IRHICommandList commandList, RHITextureHandle texture,
        RHIResourceState before, RHIResourceState after)
    {
        if (before == after)
        {
            return;
        }

        Span<RHIResourceBarrier> barriers = stackalloc RHIResourceBarrier[1];
        barriers[0] = RHIResourceBarrier.Transition(texture, before, after);
        commandList.ResourceBarrier(barriers);
    }

    private static int CountActiveMaterials(List<PostProcessMaterialEntry> entries, PostProcessStage stage)
    {
        int count = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            if (IsActive(entries[i], stage))
            {
                count++;
            }
        }

        return count;
    }

    private static bool IsActive(PostProcessMaterialEntry entry, PostProcessStage stage)
    {
        if (!entry.Enabled || !(entry.Weight > 0f) || entry.Stage != stage ||
            entry.Material.Template.Domain != MaterialDomain.PostProcess)
        {
            return false;
        }

        ShaderAsset shader = entry.Material.Template.Shader;
        return shader.Graph is { Domain: MaterialDomain.PostProcess } && shader.GraphCompilation is not null;
    }
}
