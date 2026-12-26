using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Passes;
using Aibou.Rendering.PostProcess;
using Aibou.Rendering.RenderGraph;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Resolves the HDR scene color buffer into the output backbuffer with tone mapping, vignette, and display encoding during <see cref="RenderPassStage.PostProcess"/>.
/// </summary>
internal sealed class PostProcessPass(RendererOptions options, RhiFormat outputFormat, RenderScene scene) : IRenderPass, IManagedPipelinePass
{
    public RenderPassScope Scope => RenderPassScope.PerView;

    private RenderGraphResourceId _hdrColor;
    private RenderGraphResourceId _backBuffer;
    private RenderGraphResourceId _bloomColor;

    public string Name => "PostProcessPass";
    public RenderPassStage Stage => RenderPassStage.PostProcess;
    public int Order => -1;

    /// <summary>
    /// Resolves the latest HDR color texture produced by the active post-processing chain.
    /// </summary>
    internal static RenderGraphResourceId FindHdrColor(RenderGraphBuilder builder, bool includeRetro)
    {
        var customBeforeTone = builder.FindTexture("CustomPostBeforeTonemapping");
        if (customBeforeTone.IsValid)
        {
            return customBeforeTone;
        }

        if (includeRetro)
        {
            var retro = builder.FindTexture("RetroGlow");
            if (retro.IsValid)
            {
                return retro;
            }
        }

        var mb = builder.FindTexture("MotionBlurColor");
        if (mb.IsValid)
        {
            return mb;
        }

        var dof = builder.FindTexture("DofColor");
        if (dof.IsValid)
        {
            return dof;
        }

        var taa = builder.FindTexture("TaaHistory");
        if (taa.IsValid)
        {
            return taa;
        }

        var customBeforeTemporal = builder.FindTexture("CustomPostBeforeTemporal");
        if (customBeforeTemporal.IsValid)
        {
            return customBeforeTemporal;
        }

        var ssr = builder.FindTexture("SsrColor");
        if (ssr.IsValid)
        {
            return ssr;
        }

        return builder.FindTexture("HdrColor");
    }

    public void Setup(RenderGraphBuilder builder)
    {
        _hdrColor = FindHdrColor(builder, includeRetro: true);
        bool usePostTarget = options.UseInternalResolution && !options.UseTemporalUpscaling;
        bool hasAfterTonemappingMaterials = HasActiveMaterials(scene.PostProcessMaterials,
            PostProcessStage.AfterTonemapping);
        _backBuffer = options.UseSpatialAaPass
            ? builder.DeclareTransientTexture("LdrTarget", new RhiTextureDesc(builder.PostWidth,
                builder.PostHeight, RhiFormat.R8G8B8A8_UNorm,
                RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource, DebugName: "LdrTarget"))
            : usePostTarget
            ? builder.DeclareTransientTexture("PostTarget", new RhiTextureDesc(builder.PostWidth,
                builder.PostHeight, outputFormat, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource,
                DebugName: "PostTarget"))
            : hasAfterTonemappingMaterials
            ? builder.DeclareTransientTexture("PostToneMapped", new RhiTextureDesc(builder.PostWidth,
                builder.PostHeight, outputFormat, RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource,
                DebugName: "PostToneMapped"))
            : builder.FindTexture("BackBuffer");
        _bloomColor = builder.FindTexture("BloomTexture");
        if (_bloomColor.IsValid)
        {
            builder.UseTexture(_bloomColor, RhiResourceState.ShaderResource);
        }

        builder.UseTexture(_hdrColor, RhiResourceState.ShaderResource);
        builder.UseTexture(_backBuffer, RhiResourceState.RenderTarget);
    }

    private static bool HasActiveMaterials(List<PostProcessMaterialEntry> entries, PostProcessStage stage)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            PostProcessMaterialEntry entry = entries[i];
            if (entry.Enabled && entry.Weight > 0f && entry.Stage == stage &&
                entry.Material.Template.Domain == Aibou.Rhi.Shaders.Graph.MaterialDomain.PostProcess)
            {
                return true;
            }
        }
        return false;
    }

    public void Execute(RenderGraphContext ctx)
    {
        ExecutePostProcess(ctx, ctx.GetTexture(_hdrColor), ctx.GetTexture(_backBuffer),
            ctx.GetTexture(_bloomColor));
    }
    private IRhiDevice? _pipelineDevice;
    private RhiPipelineHandle _postPipeline;
    private readonly RhiTextureHandle[] _mrtScratch = new RhiTextureHandle[4];
    private readonly uint[] _rootConstScratch = new uint[PostRootConstants.WordCount];
    private readonly PostProcessProfile _sceneBaseProfile = new("Scene");
    private readonly PostProcessProfile[] _viewProfileScratch = CreateViewProfileScratch();

    private static PostProcessProfile[] CreateViewProfileScratch()
    {
        var profiles = new PostProcessProfile[RenderScene.MaxViews + 1];
        for (int i = 0; i < profiles.Length; i++)
        {
            profiles[i] = new PostProcessProfile($"View {i}");
        }

        return profiles;
    }

    public void Initialize(RendererSubsystem renderer)
    {
        var device = renderer.RhiDevice;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        var requests = RendererBuiltInShaderRequests.PostProcess(device.ShaderTarget, renderer.ShaderLibrary?.SourceProvider);
        var postVs = compiler.Compile(requests[0]);
        var postPs = compiler.Compile(requests[1]);
        InitializeOverride(renderer, postVs, postPs);
    }

    internal void InitializeOverride(RendererSubsystem renderer, ShaderCompileResult postVs, ShaderCompileResult postPs)
    {
        var device = renderer.RhiDevice;
        _pipelineDevice = device;
        var old_postPipeline = _postPipeline;
        _postPipeline = device.CreateGraphicsPipeline(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = postVs.Bytecode,
            PixelShaderBytecode = postPs.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [renderer.Options.UseSpatialAaPass ? RhiFormat.R8G8B8A8_UNorm : device.BackBufferFormat],
            DepthMode = RhiDepthMode.Disabled,
            CullMode = RhiCullMode.None,
            BindingModel = RhiBindingModel.Post,
            VertexEntryPoint = "PostVS",
            PixelEntryPoint = "PostPS",
            DebugName = "PostProcessAcesPSO"
        });
        if (old_postPipeline.IsValid)
        {
            device.DestroyPipeline(old_postPipeline);
        }
    }

    public void Dispose()
    {
        if (_pipelineDevice is not { } device)
        {
            return;
        }

        if (_postPipeline.IsValid)
        {
            device.DestroyPipeline(_postPipeline);
        }

        _pipelineDevice = null;
    }

    internal void ExecutePostProcess(RenderGraphContext ctx, RhiTextureHandle hdrTarget, RhiTextureHandle backBuffer,
        RhiTextureHandle bloomTexture = default)
    {
        PhysicalImagingSettings? imaging = ctx.Scene.Imaging;
        bool usePhysicalImaging = imaging is not null &&
            imaging.ExposureSource != PhysicalExposureSource.Legacy;
        float physicalExposure = imaging is not null
            ? (float)imaging.GetExposureGain(
                System.Math.Max(ctx.ViewIndex, 0),
                ctx.Scene.MotionHistoryResetVersion)
            : 1f;
        bool showFalseColor = imaging?.DiagnosticMode == PhysicalDiagnosticMode.FalseColorLuminance;

        var cmd = ctx.CommandList;
        _mrtScratch[0] = backBuffer;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RhiViewport(0, 0, ctx.PostWidth, ctx.PostHeight));
        cmd.SetScissor(new RhiScissorRect(0, 0, (int)ctx.PostWidth, (int)ctx.PostHeight));
        cmd.SetPipeline(_postPipeline);
        cmd.SetTexture(0, hdrTarget);
        if (bloomTexture.IsValid)
        {
            cmd.SetTexture(1, bloomTexture);
        }

        if (ctx.Scene.ColorGradingLut.IsValid)
        {
            cmd.SetTexture(2, ctx.Scene.ColorGradingLut);
        }

        if (ctx.Scene.LensDirtTexture.IsValid)
        {
            cmd.SetTexture(3, ctx.Scene.LensDirtTexture);
        }

        PostProcessProfile? profile = ResolveViewProfile(ctx);
        var rc = new PostRootConstants
        {
            HdrTextureIndex = ctx.Renderer.RhiDevice.GetBindlessIndex(hdrTarget).Index,
            Exposure = profile?.Exposure ?? ctx.Scene.Exposure,
            VignetteStrength = profile?.VignetteIntensity ?? ctx.Scene.VignetteStrength,
            TimeSeconds = (float)ctx.TotalTimeSeconds,
            Flags = (ctx.Renderer.Options.DebugView != LightingDebugView.None ? 1u : 0u) |
                (ctx.Renderer.Options.EnableRetroPost && ctx.Scene.RetroDitherLevels > 0f ? 4u : 0u) |
                (ctx.Scene.RetroPostMode == 1u ? 8u : 0u) |
                (ctx.Scene.RetroDedither ? 16u : 0u) |
                (ctx.Scene.RetroPostMode == 2u ? 32u : 0u) |
                (ctx.Scene.Retro3dfx22BitFilter && ctx.Scene.RetroPostMode == 1u ? 64u : 0u),
            TonemapMode = (uint)(profile?.Tonemap ?? ctx.Scene.Tonemap),
            OutputEncoding = (uint)ctx.Scene.OutputEncoding,
            BloomTextureIndex = bloomTexture.IsValid ? ctx.Renderer.RhiDevice.GetBindlessIndex(bloomTexture).Index : uint.MaxValue,
            BloomIntensity = bloomTexture.IsValid ? profile?.BloomIntensity ?? ctx.Scene.BloomIntensity : 0f,
            ColorGradingLutIndex = ctx.Scene.ColorGradingLut.IsValid ? ctx.Renderer.RhiDevice.GetBindlessIndex(ctx.Scene.ColorGradingLut).Index : uint.MaxValue,
            ColorGradingLutIntensity = ctx.Scene.ColorGradingLutIntensity,
            RetroDitherLevels = ctx.Scene.RetroDitherLevels,
            FrameIndex = (uint)ctx.FrameIndex,
            ColorBlindMode = (uint)ctx.Scene.ColorBlindMode,
            ColorBlindStrength = ctx.Scene.ColorBlindStrength,
            TonemapSlope = (profile?.TonemapSettings ?? ctx.Scene.TonemapSettings).Slope,
            TonemapToe = (profile?.TonemapSettings ?? ctx.Scene.TonemapSettings).Toe,
            TonemapShoulder = (profile?.TonemapSettings ?? ctx.Scene.TonemapSettings).Shoulder,
            TonemapBlackClip = (profile?.TonemapSettings ?? ctx.Scene.TonemapSettings).BlackClip,
            TonemapWhiteClip = (profile?.TonemapSettings ?? ctx.Scene.TonemapSettings).WhiteClip,
            TonemapSaturation = (profile?.TonemapSettings ?? ctx.Scene.TonemapSettings).Saturation,
            TonemapContrast = (profile?.TonemapSettings ?? ctx.Scene.TonemapSettings).Contrast,
            TonemapPadding = 0,
            TonemapTint = (profile?.TonemapSettings ?? ctx.Scene.TonemapSettings).Tint,
            TonemapTailPadding = 0,
            ImagingFlags = (usePhysicalImaging ? 1u : 0u) | (showFalseColor ? 2u : 0u),
            PhysicalExposure = physicalExposure,
            ImagingAlignmentPadding0 = 0,
            ImagingAlignmentPadding1 = 0,
            WhiteBalanceGains = usePhysicalImaging
                ? imaging!.WhiteBalanceGains
                : Vector3.One,
            PhysicalDisplayTransform = usePhysicalImaging ? (uint)imaging!.DisplayTransform : 0u,
            FalseColorMinimumEv = imaging is not null ? (float)imaging.FalseColorMinimumEv : -8f,
            FalseColorMaximumEv = imaging is not null ? (float)imaging.FalseColorMaximumEv : 8f,
            PhysicalLuminanceUnit = (uint)PhysicalLuminanceUnit.CandelaPerSquareMetre,
            ImagingPadding2 = 0,
            FilmGrainIntensity = profile?.FilmGrainIntensity ?? ctx.Scene.FilmGrainIntensity,
            ChromaticAberration = profile?.ChromaticAberration ?? ctx.Scene.ChromaticAberration,
            LensDistortion = profile?.LensDistortion ?? ctx.Scene.LensDistortion,
            LensFlareIntensity = profile?.LensFlareIntensity ?? ctx.Scene.LensFlareIntensity,
            LensDirtIntensity = profile?.LensDirtIntensity ?? ctx.Scene.LensDirtIntensity,
            LensDirtTextureIndex = ctx.Scene.LensDirtTexture.IsValid
                ? ctx.Renderer.RhiDevice.GetBindlessIndex(ctx.Scene.LensDirtTexture).Index
                : uint.MaxValue,
            EffectsPadding0 = 0,
            EffectsPadding1 = 0
        };
        MemoryMarshal.Cast<PostRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, PostRootConstants.WordCount));
        cmd.DrawInstanced(3);
        ctx.Renderer.IncrementDrawCalls();
    }

    private PostProcessProfile? ResolveViewProfile(RenderGraphContext ctx)
    {
        int viewSlot = ctx.ViewIndex + 1;
        int overrideIndex = ctx.ViewIndex + 1;
        PostProcessCameraOverride? cameraOverride = overrideIndex >= 0 &&
            overrideIndex < ctx.Scene.PostProcessCameraOverrides.Length
                ? ctx.Scene.PostProcessCameraOverrides[overrideIndex]
                : null;
        bool hasCameraOverride = cameraOverride is { Enabled: true, Profile: not null } &&
            float.IsFinite(cameraOverride.Weight) && cameraOverride.Weight > 0f;
        PostProcessProfile? configuredBase = ctx.Scene.PostProcessProfile;
        if (configuredBase is null && ctx.Scene.PostProcessVolumes.Count == 0 && !hasCameraOverride)
        {
            return null;
        }

        PostProcessProfile baseProfile = configuredBase ?? _sceneBaseProfile;
        if (configuredBase is null)
        {
            baseProfile.Exposure = ctx.Scene.Exposure;
            baseProfile.Tonemap = ctx.Scene.Tonemap;
            baseProfile.TonemapSettings = ctx.Scene.TonemapSettings;
            baseProfile.BloomIntensity = ctx.Scene.BloomIntensity;
            baseProfile.BloomThreshold = ctx.Scene.BloomThreshold;
            baseProfile.VignetteIntensity = ctx.Scene.VignetteStrength;
            baseProfile.FilmGrainIntensity = ctx.Scene.FilmGrainIntensity;
            baseProfile.ChromaticAberration = ctx.Scene.ChromaticAberration;
            baseProfile.LensDistortion = ctx.Scene.LensDistortion;
            baseProfile.LensFlareIntensity = ctx.Scene.LensFlareIntensity;
            baseProfile.LensDirtIntensity = ctx.Scene.LensDirtIntensity;
        }

        int scratchSlot = Math.Clamp(viewSlot, 0, _viewProfileScratch.Length - 1);
        PostProcessProfile destination = _viewProfileScratch[scratchSlot];
        Vector3 cameraPosition = ctx.ViewIndex >= 0 && ctx.ViewIndex < ctx.Scene.Views.Length
            ? ctx.Scene.Views[ctx.ViewIndex].Position
            : ctx.Scene.Camera.Position;
        PostProcessVolumeBlender.Evaluate(cameraPosition, CollectionsMarshal.AsSpan(ctx.Scene.PostProcessVolumes),
            baseProfile, destination);
        if (hasCameraOverride)
        {
            cameraOverride!.Profile!.BlendInto(destination, cameraOverride.Profile,
                Math.Clamp(cameraOverride.Weight, 0f, 1f));
        }

        return destination;
    }

}
