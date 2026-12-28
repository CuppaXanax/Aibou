using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

internal sealed class HybridReflectionTracePass(RendererOptions options, bool rays, RayTracingSceneCache? rayTracingScene) : IRenderPass, IManagedPipelinePass
{
    private const int Header = 12;
    private const int Slots = RendererResourceSet.FrameSlotCount;
    private readonly RHIBufferHandle[] _uploads = new RHIBufferHandle[Slots * (ScreenViewCollection.MaxViews + 1)];
    private Vector4[] _data = [];
    private RenderGraphResourceId _depth, _hdr, _trace;
    private IRHIDevice? _device;
    private RHIPipelineHandle _pipeline;

    public string Name => nameof(HybridReflectionTracePass);
    public RenderPassStage Stage => RenderPassStage.Lighting;
    public RenderPassScope Scope => RenderPassScope.PerView;
    public int Order => 23;

    public void Setup(RenderGraphBuilder builder)
    {
        _depth = builder.FindTexture("NormalDepth");
        _hdr = builder.FindTexture("HdrColor");
        _trace = builder.DeclareTransientTexture("ReflectionTrace", new RHITextureDesc(
            builder.RenderWidth, builder.RenderHeight, RHIFormat.R16G16B16A16_Float,
            RHITextureUsage.ShaderResource | RHITextureUsage.UnorderedAccess, DebugName: "ReflectionTrace"));
        builder.UseTexture(_depth, RHIResourceState.ShaderResource);
        builder.UseTexture(_hdr, RHIResourceState.ShaderResource);
        builder.UseTexture(_trace, RHIResourceState.UnorderedAccess);
        if (rays)
        {
            RaySurfaceInputs.Declare(builder, options);
        }
    }

    public void Initialize(RendererSubsystem renderer)
    {
        var device = renderer.RHIDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        var cs = HybridReflectionTraceShader.Module.CompileShader(device, compiler,
            HybridReflectionTraceShader.Entries.ReflectionTraceCS,
            rays ? "AibouReflectionTraceRayQueryCS" : "AibouReflectionTraceScreenCS",
            RendererBuiltInShaderRequests.ReflectionDefines(rays));
        var pipeline = device.CreateComputePipeline(new RHIComputePipelineDesc
        {
            ComputeShaderBytecode = cs.Bytecode,
            EntryPoint = "ReflectionTraceCS",
            DebugName = "ReflectionTraceCSO"
        });
        Dispose();
        _pipeline = pipeline;
        _device = device;
        _data = new Vector4[Header + 3 * ReflectionProbe.MaxCount];
    }

    public void Execute(RenderGraphContext ctx)
    {
        var scene = ctx.Scene;
        var camera = scene.Camera;
        if (!Matrix4x4.Invert(camera.ViewProjectionMatrix, out var inverse))
        {
            throw new InvalidOperationException("Hybrid reflections require an invertible view projection.");
        }
        WriteMatrix(0, inverse);
        WriteMatrix(4, camera.ViewProjectionMatrix);
        _data[8] = new(camera.Position, camera.ProjectionType == CameraProjectionType.Orthographic ? camera.NearPlane : 0f);
        _data[9] = new(Vector3.Normalize(camera.Target - camera.Position), MathF.Max(options.SsrMaxDistance, 0.1f));
        float sky = options.EnableSky ? scene.Sky.IblIntensity : 0f;
        _data[10] = new(scene.Sky.GroundAlbedo * sky, MathF.Max(options.RtShadowMaxDistance, 0.1f));
        _data[11] = new(new Vector3(0.18f, 0.38f, 0.72f) * sky, 0f);
        int count = Header;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(scene.ReflectionProbes.Count, ReflectionProbe.MaxCount);
        foreach (var probe in scene.ReflectionProbes)
        {
            probe.Validate();
            _data[count++] = new(probe.Center, probe.Radius);
            _data[count++] = new(probe.Lower, 0f);
            _data[count++] = new(probe.Upper, 0f);
        }

        var cache = rayTracingScene;
        bool active = rays && cache is not null && cache.EnsureUpdated(ctx);
        var device = ctx.Device;
        ref var upload = ref _uploads[(ctx.ViewIndex + 1) * Slots + (int)(ctx.FrameIndex % Slots)];
        if (!upload.IsValid)
        {
            upload = device.CreateBuffer(new RHIBufferDesc((ulong)_data.Length * 16, RHIBufferUsage.ShaderResource,
                RHIHeapType.Upload, sizeof(float), "ReflectionData"));
        }
        device.UploadBufferData<Vector4>(upload, _data.AsSpan(0, count));
        var constants = new HybridReflectionTraceShader.ConstantsData
        {
            Width = ctx.RenderWidth, Height = ctx.RenderHeight,
            DataIndex = device.GetBindlessIndex(upload).Index,
            DepthIndex = device.GetBindlessIndex(ctx.GetTexture(_depth)).Index,
            HdrIndex = device.GetBindlessIndex(ctx.GetTexture(_hdr)).Index,
            OutputIndex = device.GetBindlessUavIndex(ctx.GetTexture(_trace)).Index,
            ProbeCount = (uint)scene.ReflectionProbes.Count,
            RecordIndex = active ? cache!.RecordSrvIndex : 0u,
            TlasIndex = active ? cache!.TlasSrvIndex : 0u,
            HasRays = active ? 1u : 0u,
            SunShadows = scene.SunLight.CastsShadows ? 1u : 0u,
            MinRayWeight = options.HybridLighting is not null ? 0.08f : 0f,
            Thickness = MathF.Max(0.01f, options.SsrThickness),
            Bias = MathF.Max(0.001f, options.RtShadowBias)
        };
        ctx.CommandList.SetPipeline(_pipeline);
        ctx.CommandList.SetRootConstants(0, MemoryMarshal.Cast<HybridReflectionTraceShader.ConstantsData, uint>(
            MemoryMarshal.CreateReadOnlySpan(ref constants, 1)));
        if (rays)
        {
            ctx.Renderer.FrameObjects!.BindRaySurfaceConstants(ctx);
        }
        ctx.CommandList.Dispatch((ctx.RenderWidth + 7) / 8, (ctx.RenderHeight + 7) / 8, 1);
    }

    private void WriteMatrix(int index, in Matrix4x4 m)
    {
        _data[index] = new(m.M11, m.M21, m.M31, m.M41);
        _data[index + 1] = new(m.M12, m.M22, m.M32, m.M42);
        _data[index + 2] = new(m.M13, m.M23, m.M33, m.M43);
        _data[index + 3] = new(m.M14, m.M24, m.M34, m.M44);
    }

    public void Dispose()
    {
        if (_device is not { } device)
        {
            return;
        }
        foreach (var upload in _uploads)
        {
            if (upload.IsValid)
            {
                device.DestroyBuffer(upload);
            }
        }
        Array.Clear(_uploads);
        device.DestroyPipeline(_pipeline);
        _device = null;
    }
}
