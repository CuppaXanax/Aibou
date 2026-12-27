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
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

/// <summary>
/// Resolves the HDR scene color buffer into the output backbuffer with tone mapping, vignette, and display encoding during <see cref="RenderPassStage.PostProcess"/>.
/// </summary>
internal sealed class PostProcessPass(RendererOptions options, RHIFormat outputFormat, RenderScene scene) : IRenderPass, IManagedPipelinePass
{
    private RHIFormat _outputFormat = outputFormat;
    private RHIDisplayOutputMode _actualOutputMode = RHIDisplayOutputMode.SdrSrgb;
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
        RHIFormat spatialAaFormat = _actualOutputMode == RHIDisplayOutputMode.SdrSrgb
            ? RHIFormat.R8G8B8A8_UNorm
            : RHIFormat.R16G16B16A16_Float;
        _backBuffer = options.UseSpatialAaPass
            ? builder.DeclareTransientTexture("LdrTarget", new RHITextureDesc(builder.PostWidth,
                builder.PostHeight, spatialAaFormat,
                RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource, DebugName: "LdrTarget"))
            : usePostTarget
            ? builder.DeclareTransientTexture("PostTarget", new RHITextureDesc(builder.PostWidth,
                builder.PostHeight, _outputFormat, RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource,
                DebugName: "PostTarget"))
            : hasAfterTonemappingMaterials
            ? builder.DeclareTransientTexture("PostToneMapped", new RHITextureDesc(builder.PostWidth,
                builder.PostHeight, _outputFormat, RHITextureUsage.RenderTarget | RHITextureUsage.ShaderResource,
                DebugName: "PostToneMapped"))
            : builder.FindTexture("BackBuffer");
        _bloomColor = builder.FindTexture("BloomTexture");
        if (_bloomColor.IsValid)
        {
            builder.UseTexture(_bloomColor, RHIResourceState.ShaderResource);
        }

        builder.UseTexture(_hdrColor, RHIResourceState.ShaderResource);
        builder.UseTexture(_backBuffer, RHIResourceState.RenderTarget);
    }

    private static bool HasActiveMaterials(List<PostProcessMaterialEntry> entries, PostProcessStage stage)
    {
        for (int i = 0; i < entries.Count; i++)
        {
            PostProcessMaterialEntry entry = entries[i];
            if (entry.Enabled && entry.Weight > 0f && entry.Stage == stage &&
                entry.Material.Template.Domain == Aibou.RHI.Shaders.Graph.MaterialDomain.PostProcess)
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
    private IRHIDevice? _pipelineDevice;
    private RHIPipelineHandle _postPipeline;
    private RHIPipelineHandle _standardPipeline;
    private RHITextureHandle _physicalGradeLut;
    private int _physicalGradeLutSignature;
    private bool _hasPhysicalGradeLutSignature;
    private RHITextureHandle _physicalDisplayViewLut;
    private OcioCubeLut? _physicalDisplayViewLutSource;
    private readonly RHITextureHandle[] _mrtScratch = new RHITextureHandle[4];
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
        var device = renderer.RHIDevice;
        _outputFormat = device.BackBufferFormat;
        _actualOutputMode = device.ActualDisplayOutputMode;
        var compiler = renderer.Compiler ?? throw new InvalidOperationException("A shader compiler is required.");
        var requests = RendererBuiltInShaderRequests.PostProcess(device.ShaderTarget, renderer.ShaderLibrary?.SourceProvider);
        var postVs = compiler.Compile(requests[0]);
        var postPs = compiler.Compile(requests[1]);
        InitializePipelines(renderer, postVs, postPs, compiler.Compile(requests[2]));
    }

    internal void InitializeOverride(RendererSubsystem renderer, ShaderCompileResult postVs, ShaderCompileResult postPs) =>
        InitializePipelines(renderer, postVs, postPs, null);

    private void InitializePipelines(RendererSubsystem renderer, ShaderCompileResult postVs,
        ShaderCompileResult postPs, ShaderCompileResult? standard)
    {
        var device = renderer.RHIDevice;
        _outputFormat = device.BackBufferFormat;
        _actualOutputMode = device.ActualDisplayOutputMode;
        _pipelineDevice = device;
        RHIPipelineHandle Create(ShaderCompileResult pixel, string entry) => device.CreateGraphicsPipeline(new RHIGraphicsPipelineDesc
        {
            VertexShaderBytecode = postVs.Bytecode,
            PixelShaderBytecode = pixel.Bytecode,
            VertexLayout = [],
            ColorTargetFormats = [renderer.Options.UseSpatialAaPass
                ? _actualOutputMode == RHIDisplayOutputMode.SdrSrgb
                    ? RHIFormat.R8G8B8A8_UNorm
                    : RHIFormat.R16G16B16A16_Float
                : device.BackBufferFormat],
            DepthMode = RHIDepthMode.Disabled,
            CullMode = RHICullMode.None,
            BindingModel = RHIBindingModel.Post,
            VertexEntryPoint = "PostVS",
            PixelEntryPoint = entry,
            DebugName = entry
        });
        var full = Create(postPs, "PostPS");
        RHIPipelineHandle lean;
        try
        {
            lean = standard is { } ps ? Create(ps, "StandardPostPS") : default;
        }
        catch
        {
            device.DestroyPipeline(full);
            throw;
        }
        if (_postPipeline.IsValid)
        {
            device.DestroyPipeline(_postPipeline);
        }
        if (_standardPipeline.IsValid)
        {
            device.DestroyPipeline(_standardPipeline);
        }
        _postPipeline = full;
        _standardPipeline = lean;
    }

    internal static bool IsStandardSdr(in PostRootConstants rc) =>
        rc.Flags == 0 && rc.ImagingFlags == 0 && rc.OutputEncoding == 0 &&
        rc.ColorBlindMode == 0 && rc.ColorGradingLutIndex == uint.MaxValue &&
        rc.LensDistortion == 0 && rc.ChromaticAberration == 0 && rc.LensFlareIntensity == 0 &&
        rc.LensDirtIntensity == 0 && rc.FilmGrainIntensity == 0;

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
        if (_standardPipeline.IsValid)
        {
            device.DestroyPipeline(_standardPipeline);
        }
        if (_physicalGradeLut.IsValid)
        {
            device.DestroyTexture(_physicalGradeLut);
            _physicalGradeLut = RHITextureHandle.Invalid;
        }
        if (_physicalDisplayViewLut.IsValid)
        {
            device.DestroyTexture(_physicalDisplayViewLut);
            _physicalDisplayViewLut = RHITextureHandle.Invalid;
        }
        _physicalDisplayViewLutSource = null;

        _pipelineDevice = null;
    }

    internal void ExecutePostProcess(RenderGraphContext ctx, RHITextureHandle hdrTarget, RHITextureHandle backBuffer,
        RHITextureHandle bloomTexture = default)
    {
        PhysicalImagingSettings? imaging = ctx.Scene.Imaging;
        bool usePhysicalImaging = imaging is not null &&
            (imaging.ExposureSource != PhysicalExposureSource.Legacy ||
                !string.IsNullOrWhiteSpace(imaging.DisplayViewLutCube));
        float physicalExposure = imaging is not null
            ? (float)imaging.GetExposureGain(
                System.Math.Max(ctx.ViewIndex, 0),
                ctx.Scene.MotionHistoryResetVersion)
            : 1f;
        bool showFalseColor = imaging?.DiagnosticMode == PhysicalDiagnosticMode.FalseColorLuminance;

        var cmd = ctx.CommandList;
        _mrtScratch[0] = backBuffer;
        cmd.SetRenderTargets(_mrtScratch.AsSpan(0, 1));
        cmd.SetViewport(new RHIViewport(0, 0, ctx.PostWidth, ctx.PostHeight));
        cmd.SetScissor(new RHIScissorRect(0, 0, (int)ctx.PostWidth, (int)ctx.PostHeight));
        RHITextureHandle physicalGradeLut = usePhysicalImaging
            ? EnsurePhysicalGradeLut(ctx.Renderer.RHIDevice, imaging!.ColorGrade)
            : RHITextureHandle.Invalid;
        PostProcessProfile? profile = ResolveViewProfile(ctx);
        var tone = profile?.TonemapSettings ?? ctx.Scene.TonemapSettings;
        RHITextureHandle physicalDisplayViewLut = usePhysicalImaging &&
            ctx.Renderer.RHIDevice.ActualDisplayOutputMode == RHIDisplayOutputMode.SdrSrgb
                ? EnsurePhysicalDisplayViewLut(ctx.Renderer.RHIDevice, imaging!)
                : RHITextureHandle.Invalid;
        var rc = new PostRootConstants
        {
            HdrTextureIndex = ctx.Renderer.RHIDevice.GetBindlessIndex(hdrTarget).Index,
            Exposure = usePhysicalImaging ? physicalExposure : profile?.Exposure ?? ctx.Scene.Exposure,
            VignetteStrength = profile?.VignetteIntensity ?? ctx.Scene.VignetteStrength,
            Flags = (ctx.Renderer.Options.DebugView != LightingDebugView.None ? 1u : 0u) |
                (ctx.Renderer.Options.EnableRetroPost && ctx.Scene.RetroDitherLevels > 0f ? 4u : 0u) |
                (ctx.Scene.RetroPostMode == 1u ? 8u : 0u) |
                (ctx.Scene.RetroDedither ? 16u : 0u) |
                (ctx.Scene.RetroPostMode == 2u ? 32u : 0u) |
                (ctx.Scene.Retro3dfx22BitFilter && ctx.Scene.RetroPostMode == 1u ? 64u : 0u),
            TonemapMode = usePhysicalImaging ? (uint)imaging!.DisplayTransform : (uint)(profile?.Tonemap ?? ctx.Scene.Tonemap),
            OutputEncoding = usePhysicalImaging
                ? (uint)ctx.Renderer.RHIDevice.ActualDisplayOutputMode
                : (uint)ctx.Scene.OutputEncoding,
            BloomTextureIndex = bloomTexture.IsValid ? ctx.Renderer.RHIDevice.GetBindlessIndex(bloomTexture).Index : uint.MaxValue,
            BloomIntensity = bloomTexture.IsValid ? profile?.BloomIntensity ?? ctx.Scene.BloomIntensity : 0f,
            ColorGradingLutIndex = ctx.Scene.ColorGradingLut.IsValid ? ctx.Renderer.RHIDevice.GetBindlessIndex(ctx.Scene.ColorGradingLut).Index : uint.MaxValue,
            ColorGradingLutIntensity = ctx.Scene.ColorGradingLutIntensity,
            RetroDitherLevels = ctx.Scene.RetroDitherLevels,
            FrameIndex = (uint)ctx.FrameIndex,
            ColorBlindMode = (uint)ctx.Scene.ColorBlindMode,
            ColorBlindStrength = ctx.Scene.ColorBlindStrength,
            TonemapSlope = usePhysicalImaging
                ? imaging!.DisplayCalibration.PaperWhiteNits
                : tone.Slope,
            TonemapToe = usePhysicalImaging
                ? imaging!.DisplayCalibration.PeakLuminanceNits
                : tone.Toe,
            TonemapShoulder = tone.Shoulder,
            TonemapBlackClip = tone.BlackClip,
            TonemapWhiteClip = tone.WhiteClip,
            TonemapSaturation = tone.Saturation,
            TonemapContrast = tone.Contrast,
            TonemapTint = usePhysicalImaging
                ? imaging!.DisplayCalibration.CalibrationGains
                : tone.Tint,
            ImagingFlags = (usePhysicalImaging ? 1u : 0u) | (showFalseColor ? 2u : 0u),
            LocalExposureStrength = usePhysicalImaging ? imaging!.LocalExposureStrength : 0f,
            LocalExposureRadiusPixels = usePhysicalImaging ? imaging!.LocalExposureRadiusPixels : 0f,
            WhiteBalanceGains = usePhysicalImaging
                ? imaging!.WhiteBalanceGains
                : Vector3.One,
            FalseColorMinimumEv = imaging is not null ? (float)imaging.FalseColorMinimumEv : -8f,
            FalseColorMaximumEv = imaging is not null ? (float)imaging.FalseColorMaximumEv : 8f,
            PhysicalGradeLutIndex = physicalGradeLut.IsValid
                ? ctx.Renderer.RHIDevice.GetBindlessIndex(physicalGradeLut).Index
                : uint.MaxValue,
            FilmGrainIntensity = profile?.FilmGrainIntensity ?? ctx.Scene.FilmGrainIntensity,
            ChromaticAberration = profile?.ChromaticAberration ?? ctx.Scene.ChromaticAberration,
            LensDistortion = profile?.LensDistortion ?? ctx.Scene.LensDistortion,
            LensFlareIntensity = profile?.LensFlareIntensity ?? ctx.Scene.LensFlareIntensity,
            LensDirtIntensity = profile?.LensDirtIntensity ?? ctx.Scene.LensDirtIntensity,
            LensDirtTextureIndex = ctx.Scene.LensDirtTexture.IsValid
                ? ctx.Renderer.RHIDevice.GetBindlessIndex(ctx.Scene.LensDirtTexture).Index
                : uint.MaxValue,
            PhysicalDisplayViewLutIndex = physicalDisplayViewLut.IsValid
                ? ctx.Renderer.RHIDevice.GetBindlessIndex(physicalDisplayViewLut).Index
                : uint.MaxValue
        };
        cmd.SetPipeline(_standardPipeline.IsValid && IsStandardSdr(in rc) ? _standardPipeline : _postPipeline);
        cmd.SetTexture(0, hdrTarget);
        if (bloomTexture.IsValid)
        {
            cmd.SetTexture(1, bloomTexture);
        }

        if (ctx.Scene.ColorGradingLut.IsValid)
        {
            cmd.SetTexture(2, ctx.Scene.ColorGradingLut);
        }

        if (physicalGradeLut.IsValid)
        {
            cmd.SetTexture(3, physicalGradeLut);
        }

        if (ctx.Scene.LensDirtTexture.IsValid)
        {
            cmd.SetTexture(4, ctx.Scene.LensDirtTexture);
        }

        if (physicalDisplayViewLut.IsValid)
        {
            cmd.SetTexture(5, physicalDisplayViewLut);
        }

        MemoryMarshal.Cast<PostRootConstants, uint>(MemoryMarshal.CreateReadOnlySpan(ref rc, 1)).CopyTo(_rootConstScratch);
        cmd.SetRootConstants(0, _rootConstScratch.AsSpan(0, PostRootConstants.WordCount));
        cmd.DrawInstanced(3);
        ctx.Renderer.IncrementDrawCalls();
    }

    private RHITextureHandle EnsurePhysicalGradeLut(IRHIDevice device, PhysicalColorGrade grade)
    {
        if (PhysicalColorGradeLut.IsIdentity(grade))
        {
            return RHITextureHandle.Invalid;
        }

        int signature = PhysicalColorGradeLut.GetSignature(grade);
        if (_hasPhysicalGradeLutSignature && signature == _physicalGradeLutSignature)
        {
            return _physicalGradeLut;
        }

        Half[] pixels = PhysicalColorGradeLut.BuildPixels(grade);
        if (!_physicalGradeLut.IsValid)
        {
            _physicalGradeLut = device.CreateTexture(new RHITextureDesc(
                (uint)PhysicalColorGradeLut.Width,
                (uint)PhysicalColorGradeLut.Height,
                RHIFormat.R16G16B16A16_Float,
                RHITextureUsage.ShaderResource | RHITextureUsage.CopyDst,
                DebugName: "PhysicalColorGradeLut"));
        }
        device.UploadTextureMip(_physicalGradeLut, MemoryMarshal.AsBytes(pixels.AsSpan()),
            (uint)PhysicalColorGradeLut.Width, (uint)PhysicalColorGradeLut.Height, 0);
        device.FlushTextureUploads();
        _physicalGradeLutSignature = signature;
        _hasPhysicalGradeLutSignature = true;
        return _physicalGradeLut;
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

    private RHITextureHandle EnsurePhysicalDisplayViewLut(IRHIDevice device, PhysicalImagingSettings settings)
    {
        OcioCubeLut? lut = settings.GetDisplayViewLut();
        if (lut is null)
        {
            return RHITextureHandle.Invalid;
        }
        if (ReferenceEquals(lut, _physicalDisplayViewLutSource))
        {
            return _physicalDisplayViewLut;
        }

        Half[] pixels = PhysicalDisplayViewLut.BuildPixels(lut);
        if (!_physicalDisplayViewLut.IsValid)
        {
            _physicalDisplayViewLut = device.CreateTexture(new RHITextureDesc(
                (uint)PhysicalDisplayViewLut.Width,
                (uint)PhysicalDisplayViewLut.Height,
                RHIFormat.R16G16B16A16_Float,
                RHITextureUsage.ShaderResource | RHITextureUsage.CopyDst,
                DebugName: "PhysicalDisplayViewLut"));
        }
        device.UploadTextureMip(_physicalDisplayViewLut, MemoryMarshal.AsBytes(pixels.AsSpan()),
            (uint)PhysicalDisplayViewLut.Width, (uint)PhysicalDisplayViewLut.Height, 0);
        device.FlushTextureUploads();
        _physicalDisplayViewLutSource = lut;
        return _physicalDisplayViewLut;
    }

}
