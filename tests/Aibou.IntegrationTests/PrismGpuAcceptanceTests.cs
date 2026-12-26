using System.Numerics;
using System.Drawing;
using Aibou.Cinematics.Movie;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Time;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Xunit.Abstractions;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class PrismGpuAcceptanceTests
{
    private readonly ITestOutputHelper _output;

    public PrismGpuAcceptanceTests(ITestOutputHelper output) => _output = output;

    [Theory]
    [InlineData("d3d12", 160, 90)]
    [InlineData("d3d12", 90, 160)]
    [InlineData("vulkan", 160, 90)]
    [InlineData("vulkan", 90, 160)]
    public void PbrGrayCard_PhysicalLightRadianceSmokeAtLandscapeAndPortraitSizes(
        string backend,
        int width,
        int height)
    {
        using IAibouHost host = CreateAvailableHost(backend, (uint)width, (uint)height);
        host.Start();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        PrismGpuFixture.ConfigureCamera(renderer, (uint)width, (uint)height);
        PrismGpuFixture.ConfigurePhysicalImaging(renderer);
        PrismGpuFixture.ConfigureGrayCardLight(renderer);
        renderer.Scene.AddInstance(
            content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(1.4f, 1.4f)),
            PrismGpuFixture.CreateGrayCardMaterial(content),
            Matrix4x4.Identity);

        host.RunFrames(3);
        ReadOnlyMemory<Half> rgba = PrismGpuFixture.Capture(renderer, host);
        Assert.Equal(width, renderer.CapturedHdrWidth);
        Assert.Equal(height, renderer.CapturedHdrHeight);
        double actualY = PrismGpuFixture.MeanCenterLuminance(rgba.Span, width, height);
        const double expectedY = 18d / Math.PI;
        double relativeError = Math.Abs(actualY - expectedY) / expectedY;
        _output.WriteLine(
            $"{backend} {width}x{height}: gray-card Y={actualY:F4} cd/m², " +
            $"expected {expectedY:F4}, relative error {relativeError:P2}.");

        Assert.True(
            relativeError <= PrismGpuFixture.GrayCardRelativeTolerance,
            $"{backend} {width}x{height}: gray-card scene-linear Y={actualY:F4} cd/m², " +
            $"expected {expectedY:F4} ±{PrismGpuFixture.GrayCardRelativeTolerance:P0}.");
        LogRendererTelemetry(renderer, backend);
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("mesa")]
    public void ConstrainedAutomaticQualityRendersBudgetedFrameAndKeepsResolutionCeiling(string backend)
    {
        const uint width = 640;
        const uint height = 360;
        using IAibouHost host = CreateAvailableHost(
            backend,
            width,
            height,
            options =>
            {
                options.GpuBandwidthBudgetBytesPerSecond = 1_500_000_000;
                options.UseAutomaticQuality().ConstrainDeviceCapabilities(RhiDeviceCapabilityLimits.Mobile);
            });
        host.Start();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        PrismGpuFixture.ConfigureCamera(renderer, width, height);

        Assert.Equal(RendererQualityPreset.Mobile, renderer.QualitySelection.Preset);
        Assert.True(renderer.QualitySelection.BandwidthBudgetMet);
        Assert.True(renderer.QualitySelection.MaximumRenderScale < 1f);
        Assert.True(renderer.Options.RenderWidth < renderer.Options.Width);
        Assert.Equal(width, renderer.Options.Width);
        Assert.Equal(height, renderer.Options.Height);

        renderer.UpdateDynamicResolution(8);
        Assert.True(renderer.Options.RenderWidth <= (uint)MathF.Round(width * renderer.QualitySelection.MaximumRenderScale));
        renderer.RequestHdrCapture();
        host.RunFrames(1);

        Assert.True(renderer.CapturedHdrWidth > 0);
        Assert.True(renderer.CapturedHdrHeight > 0);
        Assert.Equal(checked((int)(renderer.CapturedHdrWidth * renderer.CapturedHdrHeight * 4)), renderer.CapturedHdrRgba.Length);
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void ProgrammableLambertianPointLight_CalibratesInverseSquareAndExposureStops(string backend)
    {
        const int width = 160;
        const int height = 90;
        const double expectedOneMeterY = 18d / Math.PI;
        using IAibouHost host = CreateAvailableHost(backend, width, height);
        host.Start();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        PrismGpuFixture.ConfigureCamera(renderer, width, height);
        renderer.Scene.SunLight.Intensity = 0f;
        renderer.Scene.Imaging = new PhysicalImagingSettings
        {
            ExposureSource = PhysicalExposureSource.Legacy,
            DisplayTransform = PhysicalDisplayTransform.Linear
        };
        renderer.Materials!.RegisterSurface(LightEvaluatorCookShader.Surface, LightEvaluatorCookShader.Module);

        AssetHandle<AibouMaterial> lambertian = content.RegisterMaterial(new AibouMaterial
        {
            Name = "PrismIdealLambertian",
            ShaderSurfaceContractId = LightEvaluatorCookShader.Surface.ContractAssetId,
            ShaderSurfaceId = LightEvaluatorCookShader.Surface.SurfaceId,
            Scalars =
            {
                [MaterialParameterNames.Metallic] = 0f,
                [MaterialParameterNames.Roughness] = 1f
            },
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.18f, 0.18f, 0.18f, 1f)
            }
        });
        renderer.Scene.AddInstance(
            content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(1.4f, 1.4f)),
            lambertian,
            Matrix4x4.Identity);
        renderer.Scene.PointLights[0] = new PointLight
        {
            Position = new Vector3(0f, 0f, 1f),
            Range = 5f,
            Color = Vector3.One,
            Intensity = 100f,
            PhotometryMode = LightPhotometryMode.Physical,
            SourceRadiusMeters = 0.01f,
            UseRangeAttenuation = false
        };
        renderer.Scene.PointLightCount = 1;

        host.RunFrames(4);
        Half[] oneMeterRgba = PrismGpuFixture.Capture(renderer, host).ToArray();
        double oneMeterY = PrismGpuFixture.MeanCenterLuminance(oneMeterRgba, width, height);
        renderer.Scene.PointLights[0].Position = new Vector3(0f, 0f, 2f);
        host.RunFrames(2);
        Half[] twoMeterRgba = PrismGpuFixture.Capture(renderer, host).ToArray();
        double twoMeterY = PrismGpuFixture.MeanCenterLuminance(twoMeterRgba, width, height);
        double inverseSquareRatio = oneMeterY / twoMeterY;

        PhysicalImagingSettings imaging = renderer.Scene.Imaging!;
        imaging.ExposureSource = PhysicalExposureSource.Manual;
        imaging.FNumber = 2d;
        imaging.ExposureTimeSeconds = 0.25d;
        imaging.Iso = 100d;
        imaging.ExposureCompensationEv = 0d;
        host.RunFrames(3);
        byte[] displayAtZeroStops = ReadBackBuffer(host, width, height);
        imaging.ExposureCompensationEv = 1d;
        host.RunFrames(2);
        byte[] displayAtPlusOneStop = ReadBackBuffer(host, width, height);
        double displayBase = DecodeSrgb(DisplayCenterRed(displayAtZeroStops, width, height));
        double displayPlusOne = DecodeSrgb(DisplayCenterRed(displayAtPlusOneStop, width, height));
        double displayGainRatio = displayPlusOne / displayBase;

        _output.WriteLine(
            $"{backend}: ideal Lambertian Y at 1m={oneMeterY:F4} cd/m² (expected {expectedOneMeterY:F4}), " +
            $"2m={twoMeterY:F4}, inverse-square ratio={inverseSquareRatio:F3}; " +
            $"display-linear EV+1 ratio={displayGainRatio:F3}.");

        Assert.True(
            displayBase > 0d && displayPlusOne > displayBase && displayPlusOne < 1d,
            $"The exposure-stop samples must be visible and unclipped; linearized display values were {displayBase:F4} and {displayPlusOne:F4}.");
        Assert.True(
            Math.Abs(oneMeterY - expectedOneMeterY) / expectedOneMeterY <= PrismGpuFixture.IdealLambertianRelativeTolerance,
            $"The programmable Lambertian evaluator should produce {expectedOneMeterY:F4} cd/m² at one metre; got {oneMeterY:F4}.");
        Assert.True(
            Math.Abs(inverseSquareRatio - 4d) / 4d <= PrismGpuFixture.PointInverseSquareRelativeTolerance,
            $"Doubling point-light distance should quarter illuminance; measured ratio {inverseSquareRatio:F3}.");
        Assert.InRange(
            Math.Abs(displayGainRatio - 2d) / 2d,
            0d,
            PrismGpuFixture.DisplayStopRatioRelativeTolerance);
        LogRendererTelemetry(renderer, backend);
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void PhysicalImagingSettingsEdits_AfterWarmupAllocateNothingAndDoNotGrowVariants(string backend)
    {
        using IAibouHost host = CreateAvailableHost(backend, 160, 90);
        host.Start();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        PrismGpuFixture.ConfigureCamera(renderer, 160, 90);
        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = -Vector3.UnitZ,
            Color = Vector3.One,
            Intensity = 1f,
            CastsShadows = false
        };
        var imaging = new PhysicalImagingSettings
        {
            ExposureSource = PhysicalExposureSource.Manual,
            FNumber = 1d,
            ExposureTimeSeconds = 1d,
            Iso = 100d,
            DisplayTransform = PhysicalDisplayTransform.Linear
        };
        renderer.Scene.AddInstance(
            content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(1.4f, 1.4f)),
            PrismGpuFixture.CreateGrayCardMaterial(content),
            Matrix4x4.Identity);
        double[] compensationStops = [0.25d, -0.25d, 0.5d, -0.5d, 0d];
        float[] legacyExposures = [0.9f, 1.1f, 1f, 0.95f, 1.05f];
        int legacyIndex = 0;
        Action legacyFrame = () =>
        {
            renderer.Scene.Exposure = legacyExposures[legacyIndex++ % legacyExposures.Length];
            host.RunFrames(1);
        };
        long legacyBytes = PrismGpuFixture.MeasureAllocations(legacyFrame, warmupFrames: 120, measuredFrames: 30);

        renderer.Scene.Imaging = imaging;
        int editIndex = 0;
        Action physicalFrame = () =>
        {
            imaging.ExposureCompensationEv = compensationStops[editIndex++ % compensationStops.Length];
            host.RunFrames(1);
        };
        for (int i = 0; i < 120; i++)
        {
            physicalFrame();
        }

        ShaderLibrary shaderLibrary = renderer.ShaderLibrary!;
        int compiledVariants = shaderLibrary.VariantCache.CompiledCount;
        int createdPipelines = shaderLibrary.Pipelines.CreatedCount;
        int pipelineMisses = shaderLibrary.Pipelines.MissCount;
        long physicalBytes = PrismGpuFixture.MeasureAllocations(physicalFrame, warmupFrames: 0, measuredFrames: 30);

        _output.WriteLine($"{backend}: 30-frame legacy baseline={legacyBytes} B, physical edits={physicalBytes} B.");
        Assert.True(physicalBytes <= legacyBytes,
            $"{backend}: physical imaging added managed allocation over the matched legacy baseline " +
            $"({physicalBytes} B vs {legacyBytes} B over 30 frames).");
        if (backend == "d3d12")
        {
            Assert.Equal(0L, physicalBytes);
        }

        Assert.Equal(compiledVariants, shaderLibrary.VariantCache.CompiledCount);
        Assert.Equal(createdPipelines, shaderLibrary.Pipelines.CreatedCount);
        Assert.Equal(pipelineMisses, shaderLibrary.Pipelines.MissCount);
        _output.WriteLine(
            $"{backend}: steady shader counts compiled={compiledVariants}, created={createdPipelines}, misses={pipelineMisses}.");
        LogRendererTelemetry(renderer, backend);
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void MeteredExposure_AfterWarmupAddsNoCurrentThreadAllocationsOverLegacy(string backend)
    {
        const int width = 160;
        const int height = 90;
        using IAibouHost host = CreateAvailableHost(backend, width, height);
        host.Start();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        PrismGpuFixture.ConfigureCamera(renderer, width, height);
        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = -Vector3.UnitZ,
            Color = Vector3.One,
            Intensity = 1f,
            CastsShadows = false
        };
        var imaging = new PhysicalImagingSettings
        {
            ExposureSource = PhysicalExposureSource.Legacy,
            DisplayTransform = PhysicalDisplayTransform.Linear
        };
        renderer.Scene.Imaging = imaging;
        renderer.Scene.AddInstance(
            content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(1.4f, 1.4f)),
            PrismGpuFixture.CreateGrayCardMaterial(content),
            Matrix4x4.Identity);

        Action renderFrame = () => host.RunFrames(1);
        long legacyBytes = PrismGpuFixture.MeasureAllocations(
            renderFrame, warmupFrames: 120, measuredFrames: 30);

        imaging.ExposureSource = PhysicalExposureSource.Metered;
        long meteredBytes = PrismGpuFixture.MeasureAllocations(
            renderFrame, warmupFrames: 120, measuredFrames: 30);
        PhysicalImagingDiagnostics meteredDiagnostics = imaging.GetDiagnostics(0);

        _output.WriteLine(
            $"{backend}: sustained exposure allocations over 30 frames after 120-frame warmup: " +
            $"legacy={legacyBytes} B, metered={meteredBytes} B, delta={meteredBytes - legacyBytes} B; " +
            $"metered samples={meteredDiagnostics.SampledPixels}, gain={meteredDiagnostics.ExposureGain:F4}.");
        Assert.True(meteredDiagnostics.SampledPixels > 0,
            $"{backend}: sustained metered exposure should consume frame luminance samples.");
        Assert.True(
            meteredBytes <= legacyBytes,
            $"{backend}: sustained metering added current-thread allocations over the matched legacy run " +
            $"({meteredBytes} B vs {legacyBytes} B over 30 frames).");
        if (backend == "d3d12")
        {
            Assert.Equal(0L, meteredBytes);
        }

        LogRendererTelemetry(renderer, backend);
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void RotatedHdrEnvironment_ChangesChromeReflectionAndKeepsHighlightsAboveOne(string backend)
    {
        const int width = 160;
        const int height = 90;
        using IAibouHost host = CreateAvailableHost(backend, width, height);
        host.Start();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        PrismGpuFixture.ConfigureCamera(renderer, width, height, distance: 5f);
        PrismGpuFixture.ConfigurePhysicalImaging(renderer);
        renderer.Scene.SunLight.Intensity = 0f;
        renderer.Scene.Sky.IblIntensity = 1f;
        renderer.Scene.EnvironmentScale = 1f;
        renderer.Scene.Environment = CreateRotatingEnvironment();

        AssetHandle<AibouMesh> sphere = content.RegisterMesh(PrismGpuFixture.CreateSphere(0.75f));
        AssetHandle<AibouMaterial> chrome = content.RegisterMaterial(new AibouMaterial
        {
            Name = "PrismChromeSphere",
            Scalars =
            {
                [MaterialParameterNames.Metallic] = 1f,
                [MaterialParameterNames.Roughness] = 0.08f
            },
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = Vector4.One
            }
        });
        AssetHandle<AibouMaterial> matte = content.RegisterMaterial(new AibouMaterial
        {
            Name = "PrismMatteSphere",
            Scalars =
            {
                [MaterialParameterNames.Metallic] = 0f,
                [MaterialParameterNames.Roughness] = 0.75f
            },
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = Vector4.One
            }
        });
        renderer.Scene.AddInstance(sphere, chrome, Matrix4x4.CreateTranslation(-0.9f, 0f, 0f));
        renderer.Scene.AddInstance(sphere, matte, Matrix4x4.CreateTranslation(0.9f, 0f, 0f));

        host.RunFrames(4);
        Half[] unrotated = PrismGpuFixture.Capture(renderer, host).ToArray();
        renderer.Scene.EnvironmentRotationRadians = MathF.PI / 2f;
        Half[] rotated = PrismGpuFixture.Capture(renderer, host).ToArray();
        double rotationDifference = PrismGpuFixture.MeanAbsoluteRgbDifference(unrotated, rotated);
        double chromeMean = PrismGpuFixture.MeanLuminanceInRegion(unrotated, width, height, 0.39f, 0.5f);
        double matteMean = PrismGpuFixture.MeanLuminanceInRegion(unrotated, width, height, 0.61f, 0.5f);
        float maximumRadiance = PrismGpuFixture.MaxRgb(unrotated);
        _output.WriteLine(
            $"{backend}: HDR max={maximumRadiance:F3}, quarter-turn RGB MAD={rotationDifference:F4}, " +
            $"chrome Y={chromeMean:F4}, rough-sphere Y={matteMean:F4}.");

        Assert.True(
            maximumRadiance >= PrismGpuFixture.EnvironmentHighlightMinimum,
            "The HDR environment highlight must remain above one in the scene-linear capture.");
        Assert.True(
            rotationDifference >= PrismGpuFixture.EnvironmentRotationMinimumMeanAbsoluteDifference,
            "A quarter-turn environment rotation should change the standard renderer's sphere reflections.");
        Assert.True(chromeMean > 0.005d,
            "The chrome sphere should receive nonzero environment radiance.");
        Assert.True(matteMean > 0.005d,
            "The rough sphere should receive nonzero diffuse environment radiance.");
        LogRendererTelemetry(renderer, backend);
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public async Task ColorChartMotionAndMovieHalfAdapter_PreserveSceneLinearCapture(string backend)
    {
        const int width = 160;
        const int height = 90;
        using IAibouHost host = CreateAvailableHost(backend, width, height);
        host.Start();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        PrismGpuFixture.ConfigureCamera(renderer, width, height);
        PrismGpuFixture.ConfigurePhysicalImaging(renderer);

        AssetHandle<AibouMesh> chartQuad = content.RegisterMesh(
            MaterialShaderE2ETests.CreateVerticalQuad(0.65f, 0.85f));
        Vector4[] chartColors =
        [
            new(0.85f, 0.04f, 0.03f, 1f),
            new(0.03f, 0.85f, 0.04f, 1f),
            new(0.03f, 0.04f, 0.85f, 1f),
            new(0.8f, 2.5f, 0.2f, 1f)
        ];
        float[] chartPositions = [-1.15f, -0.4f, 0.4f, 1.15f];
        uint movingPatch = 0;
        for (int i = 0; i < chartColors.Length; i++)
        {
            AssetHandle<AibouMaterial> material = content.RegisterMaterial(new AibouMaterial
            {
                Name = $"PrismChartPatch{i}",
                ShadingModel = MaterialShadingModel.Unlit,
                Vectors =
                {
                    [MaterialParameterNames.BaseColor] = chartColors[i]
                }
            });
            uint instance = renderer.Scene.AddInstance(
                chartQuad,
                material,
                Matrix4x4.CreateTranslation(chartPositions[i], 0f, 0f));
            if (i == 1)
            {
                movingPatch = instance;
            }
        }

        host.RunFrames(4);
        Half[] beforeMotion = PrismGpuFixture.Capture(renderer, host).ToArray();
        AssertChartPatchDominance(beforeMotion, renderer.Scene.Camera, chartPositions[0], width, height, 0);
        AssertChartPatchDominance(beforeMotion, renderer.Scene.Camera, chartPositions[1], width, height, 1);
        AssertChartPatchDominance(beforeMotion, renderer.Scene.Camera, chartPositions[2], width, height, 2);
        Assert.True(renderer.Scene.UpdateTransform(
            movingPatch, Matrix4x4.CreateTranslation(2f, 0f, 0f)));
        Half[] afterMotion = PrismGpuFixture.Capture(renderer, host).ToArray();
        int changedPixels = PrismGpuFixture.CountChangedPixels(
            beforeMotion, afterMotion, PrismGpuFixture.MotionChannelDeltaThreshold);
        float maximumRadiance = PrismGpuFixture.MaxRgb(afterMotion);
        Assert.True(
            changedPixels >= PrismGpuFixture.MotionChangedPixelMinimum,
            $"Moving the chart patch should change at least {PrismGpuFixture.MotionChangedPixelMinimum} pixels; got {changedPixels}.");
        Assert.True(PrismGpuFixture.MaxRgb(afterMotion) > 1f,
            "The scene-linear color chart should retain its HDR patch above one.");

        var evaluator = new CallbackMovieSampleEvaluator((_, requestedWidth, requestedHeight, cancellationToken) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Equal(width, requestedWidth);
            Assert.Equal(height, requestedHeight);
            ReadOnlyMemory<Half> captured = PrismGpuFixture.Capture(renderer, host);
            return ValueTask.FromResult(captured);
        });
        var context = new MovieSampleContext(
            FrameIndex: 0,
            FrameRate: new FrameRate(24, 1),
            SubframeIndex: 0,
            SubframeCount: 1,
            SpatialSampleIndex: 0,
            SpatialSampleCount: 1,
            SpatialOffsetX: 0f,
            SpatialOffsetY: 0f,
            TimeSeconds: 0d,
            IsCut: false,
            IsWarmup: false,
            ResetHistory: false);
        float[] movieLinearRgba = new float[width * height * 4];
        await evaluator.EvaluateAsync(context, width, height, movieLinearRgba, CancellationToken.None);
        Half[] sourceHalf = renderer.CapturedHdrRgba.ToArray();
        Assert.Equal(movieLinearRgba.Length, sourceHalf.Length);
        for (int i = 0; i < movieLinearRgba.Length; i++)
        {
            Assert.Equal((float)sourceHalf[i], movieLinearRgba[i]);
        }
        _output.WriteLine(
            $"{backend}: motion changed {changedPixels} pixels; HDR chart maximum={maximumRadiance:F3}; " +
            $"movie adapter preserved {movieLinearRgba.Length} HALF channels as linear floats.");
        LogRendererTelemetry(renderer, backend);
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void TwoViewMetering_CutResetsBothHistoriesWithoutCrossViewExposureBleed(string backend)
    {
        const int width = 160;
        const int height = 90;
        using IAibouHost host = CreateAvailableHost(backend, width, height);
        host.Start();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        PrismGpuFixture.ConfigurePhysicalImaging(renderer);
        renderer.Scene.SunLight.Intensity = 0f;
        renderer.Scene.Imaging = new PhysicalImagingSettings
        {
            ExposureSource = PhysicalExposureSource.Metered,
            MeteringSpeedUp = 0d,
            MeteringSpeedDown = 0d,
            MeteringLowerClipFraction = 0d,
            MeteringUpperClipFraction = 0d,
            DisplayTransform = PhysicalDisplayTransform.Linear
        };

        renderer.ScreenViews.Add(
            PrismGpuFixture.CreateCamera(80, height, new Vector3(-2f, 0f, 0f), distance: 5f),
            new RectangleF(0f, 0f, 0.5f, 1f));
        renderer.ScreenViews.Add(
            PrismGpuFixture.CreateCamera(80, height, new Vector3(2f, 0f, 0f), distance: 5f),
            new RectangleF(0.5f, 0f, 0.5f, 1f));

        AssetHandle<AibouMesh> panel = content.RegisterMesh(
            MaterialShaderE2ETests.CreateVerticalQuad(2.4f, 2.4f));
        AssetHandle<AibouMaterial> dimMaterial = RegisterUnlit(content, "PrismMeterDim", new Vector4(0.2f, 0.2f, 0.2f, 1f));
        AssetHandle<AibouMaterial> brightMaterial = RegisterUnlit(content, "PrismMeterBright", new Vector4(0.8f, 0.8f, 0.8f, 1f));
        uint leftInstance = renderer.Scene.AddInstance(
            panel, dimMaterial, Matrix4x4.CreateTranslation(-2f, 0f, 0f));
        renderer.Scene.AddInstance(
            panel, brightMaterial, Matrix4x4.CreateTranslation(2f, 0f, 0f));

        host.RunFrames(8);
        PhysicalImagingDiagnostics beforeCutLeft = renderer.Scene.Imaging.GetDiagnostics(0);
        PhysicalImagingDiagnostics beforeCutRight = renderer.Scene.Imaging.GetDiagnostics(1);
        Assert.True(beforeCutLeft.SampledPixels > 0);
        Assert.True(beforeCutRight.SampledPixels > 0);
        Assert.True(beforeCutLeft.ExposureGain > beforeCutRight.ExposureGain * 2d,
            $"Dim and bright views should meter independently; gains were {beforeCutLeft.ExposureGain:F4} and {beforeCutRight.ExposureGain:F4}.");

        Assert.True(renderer.Scene.SetMaterial(leftInstance, brightMaterial));
        renderer.Scene.ResetMotionHistory();
        host.RunFrames(1);
        PhysicalImagingDiagnostics afterCutLeft = renderer.Scene.Imaging.GetDiagnostics(0);
        PhysicalImagingDiagnostics afterCutRight = renderer.Scene.Imaging.GetDiagnostics(1);
        _output.WriteLine(
            $"{backend}: pre-cut gains=({beforeCutLeft.ExposureGain:F4},{beforeCutRight.ExposureGain:F4}), " +
            $"post-cut=({afterCutLeft.ExposureGain:F4},{afterCutRight.ExposureGain:F4}), " +
            $"samples=({afterCutLeft.SampledPixels},{afterCutRight.SampledPixels}).");

        Assert.True(afterCutLeft.ExposureGain < beforeCutLeft.ExposureGain * 0.4d,
            "After the cut, the formerly dim view must meter the brighter scene.");
        Assert.InRange(afterCutLeft.ExposureGain / afterCutRight.ExposureGain, 0.9d, 1.1d);
        LogRendererTelemetry(renderer, backend);
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void OrthographicLensShift_MovesTheRenderedProbeByTheFittedGateFraction(string backend)
    {
        const int width = 160;
        const int height = 90;
        const int expectedShiftPixels = width / 4;
        const int pixelPositionTolerance = 2;
        using IAibouHost host = CreateAvailableHost(backend, width, height);
        host.Start();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        PrismGpuFixture.ConfigurePhysicalImaging(renderer);
        CameraState camera = PrismGpuFixture.CreateCamera(width, height, Vector3.Zero, distance: 3f);
        camera.Lens = null;
        camera.ProjectionType = CameraProjectionType.Orthographic;
        camera.OrthographicHeight = 4f;
        camera.LensShift = Vector2.Zero;
        camera.UpdateMatrices(0, enableJitter: false);
        renderer.Scene.Camera = camera;

        AssetHandle<AibouMaterial> red = RegisterUnlit(content, "PrismOrthographicProbe", new Vector4(1f, 0f, 0f, 1f));
        renderer.Scene.AddInstance(
            content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(1f, 1f)),
            red,
            Matrix4x4.Identity);
        host.RunFrames(3);
        PixelBounds unshifted = FindRedBounds(PrismGpuFixture.Capture(renderer, host).Span, width, height);

        camera = renderer.Scene.Camera;
        camera.LensShift = new Vector2(0.25f, 0f);
        camera.ResetHistory();
        renderer.Scene.Camera = camera;
        renderer.Scene.ResetMotionHistory();
        PixelBounds shifted = FindRedBounds(PrismGpuFixture.Capture(renderer, host).Span, width, height);
        double measuredDelta = shifted.CenterX - unshifted.CenterX;
        _output.WriteLine(
            $"{backend}: orthographic probe center {unshifted.CenterX:F1}->{shifted.CenterX:F1}px " +
            $"(delta {measuredDelta:F1}px, expected {expectedShiftPixels}); " +
            $"bounds {unshifted.Width}x{unshifted.Height}->{shifted.Width}x{shifted.Height}.");

        Assert.InRange(Math.Abs(measuredDelta - expectedShiftPixels), 0d, (double)pixelPositionTolerance);
        Assert.InRange(Math.Abs(shifted.Width - unshifted.Width), 0, 1);
        Assert.InRange(Math.Abs(shifted.Height - unshifted.Height), 0, 1);
        LogRendererTelemetry(renderer, backend);
    }

    private void LogRendererTelemetry(RendererSubsystem renderer, string backend)
    {
        RendererMetrics metrics = renderer.RendererMetrics;
        ShaderLibrary? library = renderer.ShaderLibrary;
        int cachedSurfaceVariants = 0;
        int compiledShaderStages = 0;
        int pipelinesCreated = 0;
        int pipelineMisses = 0;
        if (library is not null)
        {
            compiledShaderStages = library.VariantCache.CompiledCount;
            pipelinesCreated = library.Pipelines.CreatedCount;
            pipelineMisses = library.Pipelines.MissCount;
            foreach (ShaderAsset asset in library.AllAssets)
            {
                if (asset.SurfaceReference is not null)
                {
                    cachedSurfaceVariants += library.Pipelines.GetCachedSurfaceVariants(asset).Count;
                }
            }
        }

        _output.WriteLine(
            $"{backend} renderer telemetry: compiledShaderStages={compiledShaderStages}, " +
            $"cachedSurfacePipelineVariants={cachedSurfaceVariants}, pipelinesCreatedTotal={pipelinesCreated}, " +
            $"pipelineMissesTotal={pipelineMisses}, framePipelineMisses={metrics.PipelineMissesLastFrame}, " +
            $"drawCalls={metrics.DrawCallsLastFrame}, entities={metrics.EntitiesLastFrame}, " +
            $"contentUploads={renderer.ContentUploadsLastFrame}, uploadBytes={renderer.RhiDevice.LastFrameUploadBytes}; " +
            $"frameCPU={metrics.CpuFrameMilliseconds:F3}ms, frameGPU={metrics.GpuFrameMilliseconds:F3}ms, " +
            $"fenceWait={renderer.RhiDevice.LastFrameFenceWaitMs:F3}ms, " +
            $"graphPasses={renderer.RenderGraphPassesCount}, graphBarriers={renderer.RenderGraphBarriersLastFrame}; " +
            $"managedFrameBytes={metrics.ManagedAllocatedBytesLastFrame}, " +
            $"gpuAssetMemory={metrics.GpuAssetResidentBytes}B/{metrics.GpuAssetResidentResources} resources.");

        ReadOnlySpan<Aibou.Rendering.RenderGraph.RenderPassProfileEntry> profiles = renderer.LastPassProfiles;
        for (int i = 0; i < profiles.Length; i++)
        {
            ref readonly Aibou.Rendering.RenderGraph.RenderPassProfileEntry profile = ref profiles[i];
            _output.WriteLine(
                $"{backend} pass {profile.PassName}: CPU={profile.CpuDurationMs:F3}ms, " +
                $"GPU={profile.GpuDurationMs:F3}ms.");
        }
    }

    private static AssetHandle<AibouMaterial> RegisterUnlit(ContentManager content, string name, Vector4 color) =>
        content.RegisterMaterial(new AibouMaterial
        {
            Name = name,
            ShadingModel = MaterialShadingModel.Unlit,
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = color
            }
        });

    private static PixelBounds FindRedBounds(ReadOnlySpan<Half> rgba, int width, int height)
    {
        int left = width;
        int top = height;
        int right = -1;
        int bottom = -1;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int offset = (y * width + x) * 4;
                if ((float)rgba[offset] <= 0.8f ||
                    (float)rgba[offset + 1] >= 0.1f ||
                    (float)rgba[offset + 2] >= 0.1f)
                {
                    continue;
                }

                left = Math.Min(left, x);
                top = Math.Min(top, y);
                right = Math.Max(right, x);
                bottom = Math.Max(bottom, y);
            }
        }

        Assert.True(right >= left && bottom >= top, "The orthographic probe should be visible in the HDR capture.");
        return new PixelBounds(left, top, right, bottom);
    }

    private static byte[] ReadBackBuffer(IAibouHost host, int width, int height)
    {
        IRhiDevice device = host.Services.GetRequiredService<IRhiDevice>();
        byte[] rgba = new byte[checked(width * height * 4)];
        Assert.True(device.TryReadbackTexture2D(
            device.GetBackBufferTexture(), rgba, out uint actualWidth, out uint actualHeight));
        Assert.Equal((uint)width, actualWidth);
        Assert.Equal((uint)height, actualHeight);
        return rgba;
    }

    private static byte DisplayCenterRed(byte[] rgba, int width, int height) =>
        rgba[(height / 2 * width + width / 2) * 4];

    private static double DecodeSrgb(byte encoded)
    {
        double value = encoded / 255d;
        return value <= 0.04045d
            ? value / 12.92d
            : Math.Pow((value + 0.055d) / 1.055d, 2.4d);
    }

    private readonly record struct PixelBounds(int Left, int Top, int Right, int Bottom)
    {
        public double CenterX => (Left + Right) * 0.5d;
        public int Width => Right - Left + 1;
        public int Height => Bottom - Top + 1;
    }

    private static void AssertChartPatchDominance(
        Half[] rgba,
        in CameraState camera,
        float worldX,
        int width,
        int height,
        int dominantChannel)
    {
        (int x, int y) = MaterialShaderE2ETests.ProjectWorldToPixel(
            camera,
            new Vector3(worldX, 0f, 0f),
            (uint)width,
            (uint)height);
        int offset = (y * width + x) * 4;
        float red = (float)rgba[offset];
        float green = (float)rgba[offset + 1];
        float blue = (float)rgba[offset + 2];
        float dominant = dominantChannel switch
        {
            0 => red,
            1 => green,
            2 => blue,
            _ => throw new ArgumentOutOfRangeException(nameof(dominantChannel))
        };
        float otherMaximum = dominantChannel switch
        {
            0 => MathF.Max(green, blue),
            1 => MathF.Max(red, blue),
            2 => MathF.Max(red, green),
            _ => throw new ArgumentOutOfRangeException(nameof(dominantChannel))
        };

        Assert.True(dominant > otherMaximum * 2f,
            $"Color-chart patch at x={worldX} should be channel {dominantChannel}-dominant; got ({red:F3}, {green:F3}, {blue:F3}).");
    }

    private static HdrEnvironment CreateRotatingEnvironment()
    {
        const int width = 16;
        const int height = 8;
        var pixels = new Vector3[width * height];
        Array.Fill(pixels, new Vector3(0.025f));
        for (int y = 2; y <= 5; y++)
        {
            for (int x = 0; x < 3; x++)
            {
                pixels[y * width + x] = new Vector3(24f, 12f, 6f);
                pixels[y * width + (width - 1 - x)] = new Vector3(24f, 12f, 6f);
            }
        }

        return new HdrEnvironment(width, height, pixels);
    }

    private IAibouHost CreateAvailableHost(
        string backend,
        uint width,
        uint height,
        Action<RendererOptions>? configure = null)
    {
        bool mesa = backend == "mesa";
        string actualBackend = mesa ? "vulkan" : backend;
        (bool available, string detail) = mesa
            ? PrismGpuFixture.ProbeMesaVulkanBackend()
            : PrismGpuFixture.ProbeBackend(actualBackend);
        _output.WriteLine($"Backend {backend}: {(available ? "available" : "unavailable")} — {detail}");
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} unavailable: {detail}");
        }

        return PrismGpuFixture.CreateHost(
            actualBackend,
            width,
            height,
            configure,
            adapterPreference: mesa ? RhiAdapterPreference.Software : RhiAdapterPreference.Default);
    }
}
