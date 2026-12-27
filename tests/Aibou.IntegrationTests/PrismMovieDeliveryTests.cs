using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Audio.Mixing;
using Aibou.Cinematics.Movie;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Math;
using Aibou.Core.Time;
using Aibou.GameTest.Rendering;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Xunit;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
public sealed class PrismMovieDeliveryTests
{
    private const int Width = 90;
    private const int Height = 160;
    private const int FrameCount = 3;

    [Fact]
    public async Task PortraitCapture_ResumesIdenticalExrAndPngPreviewEncodesLinearPixelsOnce()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw Xunit.Sdk.SkipException.ForSkip("Prism movie delivery requires Windows D3D12 WARP.");
        }

        string root = Path.Combine(AppContext.BaseDirectory, "prism-movie-" + Guid.NewGuid().ToString("N"));
        string continuousDirectory = Path.Combine(root, "continuous");
        string resumedDirectory = Path.Combine(root, "resumed");
        string previewDirectory = Path.Combine(root, "preview");
        Directory.CreateDirectory(root);
        try
        {
            using IAibouHost host = CreateWarpPortraitHost();
            host.Start();
            RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
            ContentManager content = host.Services.GetRequiredService<ContentManager>();
            PhysicalImagingSettings movieImaging = CreateMovieImagingSettings();
            PortraitScene scene = CreatePortraitScene(renderer, content, movieImaging);
            host.RunFrames(3);

            var continuousCaptures = new Half[FrameCount][];
            MovieExportOptions continuousOptions = CreateOptions(continuousDirectory, MovieImageFormat.OpenExrHalf);
            MovieExportResult continuous = await new MovieExporter(
                CreateEvaluator(
                    renderer,
                    host,
                    scene,
                    captureObserver: (context, rgba) => continuousCaptures[checked((int)context.FrameIndex)] = rgba.ToArray()),
                new AudioMixer()).ExportAsync(continuousOptions);

            Assert.Equal(FrameCount, continuous.RenderedFrames);
            Assert.Equal(0, continuous.ResumedFrames);
            Assert.True(PrismGpuFixture.MaxRgb(continuousCaptures[0]) < 1f, "The initial interior should remain dark.");
            Assert.True(PrismGpuFixture.MaxRgb(continuousCaptures[1]) > 1f, "The incoming window should retain HDR highlights.");
            Assert.True(
                PrismGpuFixture.CountChangedPixels(continuousCaptures[1], continuousCaptures[2], PrismGpuFixture.MotionChannelDeltaThreshold) > 0,
                "The portrait should move deterministically between requested samples.");

            HdrEnvironment deliveredHdr = HdrEnvironmentCodec.Import(File.ReadAllBytes(continuous.FramePaths[1]));
            Assert.Equal(Width, deliveredHdr.Width);
            Assert.Equal(Height, deliveredHdr.Height);
            Assert.True(deliveredHdr.Pixels.Span.ToArray().Max(pixel => Math.Max(pixel.X, Math.Max(pixel.Y, pixel.Z))) > 1f);

            using var interruption = new CancellationTokenSource();
            MovieExportOptions resumedOptions = CreateOptions(resumedDirectory, MovieImageFormat.OpenExrHalf);
            var interruptedEvaluator = CreateEvaluator(renderer, host, scene, context =>
            {
                if (context.FrameIndex == 1)
                {
                    interruption.Cancel();
                }
            });
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                new MovieExporter(interruptedEvaluator, new AudioMixer()).ExportAsync(
                    resumedOptions,
                    cancellationToken: interruption.Token));

            Assert.True(File.Exists(Path.Combine(resumedDirectory, "frame_00000000.exr")));
            Assert.False(File.Exists(Path.Combine(resumedDirectory, "frame_00000001.exr")));
            MovieExportResult resumed = await new MovieExporter(
                CreateEvaluator(renderer, host, scene),
                new AudioMixer()).ExportAsync(resumedOptions with { Resume = true });
            Assert.Equal(2, resumed.RenderedFrames);
            Assert.Equal(1, resumed.ResumedFrames);
            for (int frame = 0; frame < FrameCount; frame++)
            {
                Assert.Equal(File.ReadAllBytes(continuous.FramePaths[frame]), File.ReadAllBytes(resumed.FramePaths[frame]));
            }

            var previewCaptures = new Half[FrameCount][];
            int transformCalls = 0;
            MoviePngDisplayTransform displayTransform = (rgba, width, height) =>
            {
                transformCalls++;
                movieImaging.MoviePngDisplayTransform(rgba, width, height);
            };
            MovieExportOptions previewOptions = CreateOptions(previewDirectory, MovieImageFormat.Png) with
            {
                PngDisplayTransform = displayTransform,
                PngDisplayTransformFingerprint = "prism-linear-preview-v1",
            };
            MovieExportResult preview = await new MovieExporter(
                CreateEvaluator(
                    renderer,
                    host,
                    scene,
                    captureObserver: (context, rgba) => previewCaptures[checked((int)context.FrameIndex)] = rgba.ToArray()),
                new AudioMixer()).ExportAsync(previewOptions);
            Assert.Equal(FrameCount, transformCalls);
            GameTestFrameCapture previewFrame = GameTestFrameCapture.LoadPng(preview.FramePaths[1]);
            string goldenPath = GoldenPath("prism-movie-portrait-window.png");
            GameTestGoldenImage.AssertMatches(
                previewFrame,
                goldenPath,
                ArtifactDirectory(),
                maxRootMeanSquareError: 2.0,
                minStructuralSimilarity: 0.98);
            AssertPngPixelMatchesSingleSrgbEncode(
                File.ReadAllBytes(preview.FramePaths[1]),
                previewCaptures[1],
                ComputeManualGainForOracle(movieImaging));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static IAibouHost CreateWarpPortraitHost() =>
        AibouHostBuilder.Create()
            .UseD3D12RHI(options =>
            {
                options.InitialWidth = Width;
                options.InitialHeight = Height;
                options.AdapterPreference = RHIAdapterPreference.Software;
            })
            .AddContentSystem()
            .AddStandard3DRenderer(options =>
            {
                options.Width = Width;
                options.Height = Height;
                options.EnableTemporalJitter = false;
                options.EnableTaa = false;
                options.EnableSsao = false;
                options.EnableProbeGi = false;
                options.EnableBloom = false;
                options.EnableFxaa = false;
                options.EnableScreenSpaceOutlines = false;
                options.EnableClusteredLighting = false;
                options.MaxShadowedSpotLights = 0;
                options.ClearColor = new Color4(0f, 0f, 0f, 1f);
            })
            .Build();

    private static PortraitScene CreatePortraitScene(
        RendererSubsystem renderer,
        ContentManager content,
        PhysicalImagingSettings movieImaging)
    {
        PrismGpuFixture.ConfigureCamera(renderer, Width, Height, distance: 2.8f);
        renderer.Scene.Imaging = movieImaging;
        renderer.Scene.SunLight.Intensity = 0f;

        AssetHandle<AibouMesh> sphere = content.RegisterMesh(PrismGpuFixture.CreateSphere(0.24f, rings: 12, slices: 16));
        AssetHandle<AibouMesh> eyeSphere = content.RegisterMesh(PrismGpuFixture.CreateSphere(0.035f, rings: 8, slices: 12));
        AssetHandle<AibouMesh> pupilSphere = content.RegisterMesh(PrismGpuFixture.CreateSphere(0.016f, rings: 8, slices: 12));
        AssetHandle<AibouMesh> wallQuad = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(1.2f, 1.6f));
        AssetHandle<AibouMesh> windowQuad = content.RegisterMesh(MaterialShaderE2ETests.CreateVerticalQuad(0.22f, 0.5f));

        AssetHandle<AibouMaterial> wall = RegisterUnlit(content, "PrismMovieInterior", new Vector4(0.012f, 0.016f, 0.022f, 1f));
        AssetHandle<AibouMaterial> face = RegisterUnlit(content, "PrismMovieFace", new Vector4(0.13f, 0.075f, 0.045f, 1f));
        AssetHandle<AibouMaterial> eye = RegisterUnlit(content, "PrismMovieEye", new Vector4(0.75f, 0.78f, 0.82f, 1f));
        AssetHandle<AibouMaterial> pupil = RegisterUnlit(content, "PrismMoviePupil", new Vector4(0.008f, 0.006f, 0.004f, 1f));
        AssetHandle<AibouMaterial> window = RegisterUnlit(content, "PrismMovieWindow", new Vector4(8f, 5f, 3f, 1f));

        uint wallInstance = renderer.Scene.AddInstance(wallQuad, wall, Matrix4x4.CreateTranslation(0f, 0f, -0.55f));
        uint faceInstance = renderer.Scene.AddInstance(sphere, face, Matrix4x4.Identity);
        uint leftEyeInstance = renderer.Scene.AddInstance(eyeSphere, eye, Matrix4x4.Identity);
        uint rightEyeInstance = renderer.Scene.AddInstance(eyeSphere, eye, Matrix4x4.Identity);
        uint leftPupilInstance = renderer.Scene.AddInstance(pupilSphere, pupil, Matrix4x4.Identity);
        uint rightPupilInstance = renderer.Scene.AddInstance(pupilSphere, pupil, Matrix4x4.Identity);
        uint windowInstance = renderer.Scene.AddInstance(windowQuad, window, Matrix4x4.Identity);
        return new PortraitScene(
            renderer,
            wallInstance,
            faceInstance,
            leftEyeInstance,
            rightEyeInstance,
            leftPupilInstance,
            rightPupilInstance,
            windowInstance);
    }

    private static CallbackMovieSampleEvaluator CreateEvaluator(
        RendererSubsystem renderer,
        IAibouHost host,
        PortraitScene scene,
        Action<MovieSampleContext>? afterCapture = null,
        Action<MovieSampleContext, ReadOnlyMemory<Half>>? captureObserver = null) =>
        new((context, width, height, cancellationToken) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Equal((Width, Height), (width, height));
            scene.Apply(context);
            ReadOnlyMemory<Half> captured = PrismGpuFixture.Capture(renderer, host);
            captureObserver?.Invoke(context, captured);
            afterCapture?.Invoke(context);
            return ValueTask.FromResult(captured);
        });

    private static AssetHandle<AibouMaterial> RegisterUnlit(ContentManager content, string name, Vector4 color) =>
        content.RegisterMaterial(new AibouMaterial
        {
            Name = name,
            ShadingModel = MaterialShadingModel.Unlit,
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = color,
            },
        });

    private static MovieExportOptions CreateOptions(string outputDirectory, MovieImageFormat format) => new()
    {
        OutputDirectory = outputDirectory,
        SequenceFingerprint = "prism-portrait-dark-to-window-v1",
        AudioFingerprint = "silent-v1",
        Width = Width,
        Height = Height,
        FrameRate = new FrameRate(24, 1),
        FrameCount = FrameCount,
        ImageFormat = format,
    };

    private static PhysicalImagingSettings CreateMovieImagingSettings() => new()
    {
        ExposureSource = PhysicalExposureSource.Manual,
        FNumber = 1d,
        ExposureTimeSeconds = 1d / 60d,
        Iso = 100d,
        ExposureCompensationEv = 8d,
        WhiteBalanceGains = Vector3.One,
        DisplayTransform = PhysicalDisplayTransform.Reinhard,
    };

    private static double ComputeManualGainForOracle(PhysicalImagingSettings imaging)
    {
        double ev100 =
            (2d * Math.Log2(imaging.FNumber)) -
            Math.Log2(imaging.ExposureTimeSeconds) +
            Math.Log2(100d / imaging.Iso);
        return Math.Pow(2d, imaging.ExposureCompensationEv - ev100) / 1.2d;
    }

    private static void AssertPngPixelMatchesSingleSrgbEncode(byte[] png, Half[] capturedLinearRgba, double manualGain)
    {
        (int width, int height, byte[] rawRows) = DecodePng(png);
        Assert.Equal((Width, Height), (width, height));

        int brightestPixel = 0;
        float brightestValue = float.NegativeInfinity;
        for (int pixel = 0; pixel < width * height; pixel++)
        {
            int offset = pixel * 4;
            float value = Math.Max((float)capturedLinearRgba[offset],
                Math.Max((float)capturedLinearRgba[offset + 1], (float)capturedLinearRgba[offset + 2]));
            if (value > brightestValue)
            {
                brightestValue = value;
                brightestPixel = pixel;
            }
        }

        int x = brightestPixel % width;
        int y = brightestPixel / width;
        int rowOffset = y * (width * 4 + 1);
        Assert.Equal((byte)0, rawRows[rowOffset]);
        int pngOffset = rowOffset + 1 + x * 4;
        int linearOffset = brightestPixel * 4;
        for (int channel = 0; channel < 3; channel++)
        {
            float exposed = (float)capturedLinearRgba[linearOffset + channel] * (float)manualGain;
            float independentlyMapped = exposed / (1f + exposed);
            byte expected = ToSrgbByte(independentlyMapped);
            Assert.Equal(expected, rawRows[pngOffset + channel]);
        }

        Assert.Equal(ToByte((float)capturedLinearRgba[linearOffset + 3]), rawRows[pngOffset + 3]);
    }

    private static (int Width, int Height, byte[] Rows) DecodePng(byte[] png)
    {
        int width = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4));
        int height = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4));
        using var compressed = new MemoryStream();
        for (int position = 8; position < png.Length;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(position, 4));
            if (png.AsSpan(position + 4, 4).SequenceEqual("IDAT"u8))
            {
                compressed.Write(png.AsSpan(position + 8, length));
            }

            position += length + 12;
        }

        compressed.Position = 0;
        using var decoder = new ZLibStream(compressed, CompressionMode.Decompress);
        using var rows = new MemoryStream();
        decoder.CopyTo(rows);
        return (width, height, rows.ToArray());
    }

    private static byte ToSrgbByte(float linear)
    {
        linear = Math.Clamp(float.IsFinite(linear) ? linear : 0f, 0f, 1f);
        float srgb = linear <= 0.0031308f
            ? linear * 12.92f
            : (1.055f * MathF.Pow(linear, 1f / 2.4f)) - 0.055f;
        return ToByte(srgb);
    }

    private static byte ToByte(float value) =>
        (byte)Math.Clamp((int)MathF.Round(Math.Clamp(float.IsFinite(value) ? value : 0f, 0f, 1f) * 255f), 0, 255);

    private static string GoldenPath(string name, [CallerFilePath] string source = "") =>
        Path.Combine(Path.GetDirectoryName(source)!, "Goldens", name);

    private static string ArtifactDirectory() =>
        Environment.GetEnvironmentVariable("AIBOU_TEST_ARTIFACTS") is { Length: > 0 } root
            ? Path.Combine(root, "golden")
            : Path.Combine(AppContext.BaseDirectory, "artifacts", "golden");

    private sealed record PortraitScene(
        RendererSubsystem Renderer,
        uint Wall,
        uint Face,
        uint LeftEye,
        uint RightEye,
        uint LeftPupil,
        uint RightPupil,
        uint Window)
    {
        public void Apply(MovieSampleContext context)
        {
            long frame = context.FrameIndex;
            float motion = (frame - 1) * 0.11f;
            float faceX = -0.08f + motion;
            Renderer.Scene.UpdateTransform(Wall, Matrix4x4.CreateTranslation(0f, 0f, -0.55f));
            Renderer.Scene.UpdateTransform(Face, Matrix4x4.CreateTranslation(faceX, -0.03f, 0f));
            Renderer.Scene.UpdateTransform(LeftEye, Matrix4x4.CreateTranslation(faceX - 0.075f, 0.045f, 0.22f));
            Renderer.Scene.UpdateTransform(RightEye, Matrix4x4.CreateTranslation(faceX + 0.075f, 0.045f, 0.22f));
            Renderer.Scene.UpdateTransform(LeftPupil, Matrix4x4.CreateTranslation(faceX - 0.075f, 0.045f, 0.254f));
            Renderer.Scene.UpdateTransform(RightPupil, Matrix4x4.CreateTranslation(faceX + 0.075f, 0.045f, 0.254f));
            float windowX = frame == 0 ? 2f : 0.34f;
            Renderer.Scene.UpdateTransform(Window, Matrix4x4.CreateTranslation(windowX, 0.25f, -0.48f));
            if (context.ResetHistory)
            {
                Renderer.Scene.ResetMotionHistory();
            }
        }
    }
}
