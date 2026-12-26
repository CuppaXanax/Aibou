using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.GameTest.Rendering;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rhi;
using Xunit;
using Xunit.Abstractions;

namespace Aibou.IntegrationTests;

[Trait(TestCategory.Name, TestCategory.Gpu)]
[Collection("AllocationGate")]
public sealed class PrincipledGpuTests(ITestOutputHelper output)
{
    private const int Width = 128;
    private const int Height = 128;
    private const string ContactSheetEnvironmentVariable = "AIBOU_PRINCIPLED_GPU_CONTACT_SHEET";

    private static readonly string[] ModeNames =
    [
        "standard",
        "coat",
        "fabric",
        "anisotropy",
        "thin transmission (backlit)",
        "iridescence",
        "skin",
        "eye",
        "hair",
        "ramp + silhouette outline"
    ];

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void LayeredMaterials_MasksBrushingFilmAndAbsorptionChangeHdr(string backend)
    {
        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} unavailable: {detail}");
        }

        using IAibouHost host = PrismGpuFixture.CreateHost(backend, CellSize, CellSize);
        host.Start();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        IRhiDevice device = host.Services.GetRequiredService<IRhiDevice>();
        PrismGpuFixture.ConfigurePhysicalImaging(renderer);
        PrismGpuFixture.ConfigureCamera(renderer, CellSize, CellSize, distance: 4.6f);
        Vector3 key = Vector3.Normalize(new Vector3(-0.65f, -0.4f, -1f));
        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = key, Color = Vector3.One, Intensity = 100f,
            PhotometryMode = LightPhotometryMode.Physical, CastsShadows = false
        };
        var sphere = content.RegisterMesh(PrismGpuFixture.CreateSphere(0.9f, rings: 80, slices: 128));
        var mask = content.RegisterTexture(new AibouTexture { Width = 1, Height = 1, IsSrgb = false, RgbaPixels = [0, 0, 0, 0] });
        Half[] Render(string name, PhysicalMaterialProfile p, bool masked = false, bool backlit = false, float filmNm = 380f)
        {
            renderer.Scene.SunLight.Direction = backlit ? -key : key;
            var asset = new AibouMaterial { Name = name };
            asset.SetScalar(MaterialParameterNames.Roughness, 0.37f);
            asset.SetScalar(MaterialParameterNames.PrincipledFilmNm, filmNm);
            asset.SetVector(MaterialParameterNames.BaseColor, new Vector4(0.45f, 0.32f, 0.16f, 1f));
            p.ApplyTo(asset);
            if (masked)
            {
                asset.SetTexture(MaterialParameterNames.Custom0, mask);
            }
            uint id = renderer.Scene.AddInstance(sphere, content.RegisterMaterial(asset), Matrix4x4.Identity);
            try
            {
                host.RunFrames(3);
                Half[] pixels = PrismGpuFixture.Capture(renderer, host).ToArray();
                Assert.True(Array.TrueForAll(pixels, Half.IsFinite), $"{name}: non-finite HDR output");
                return pixels;
            }
            finally
            {
                renderer.Scene.RemoveInstance(id);
            }
        }

        void Different(string label, Half[] a, Half[] b)
        {
            double difference = MeanCenterRgbDifference(a, b, CellSize, CellSize);
            output.WriteLine($"{backend} {label}: mean central HDR difference {difference:F6}");
            Assert.True(difference > 0.001, $"{label} did not change the rendered sphere.");
        }

        PhysicalMaterialProfile plain = PhysicalMaterialProfile.Default;
        var lacquer = plain with { Coat = 1f, CoatIor = 1.7f, Sheen = 0.6f, SheenColor = new Vector3(0.9f, 0.3f, 0.1f) };
        var brushed = lacquer with { Anisotropy = 0.93f };
        var film = plain with { Iridescence = 1f, FilmIor = 2.2f };
        var sheet = plain with { Transmission = 1f };
        Half[] baseImage = Render("Substrate", plain);
        Half[] coat = Render("Lacquer", lacquer);
        Half[] horizontal = Render("Horizontal", brushed);
        Half[] vertical = Render("Vertical", brushed with { Rotation = MathF.PI / 2f });
        Half[] pearl = Render("Pearl", film);
        Half[] amber = Render("Amber", sheet with { Absorption = new Vector3(0.05f, 1.2f, 4f) }, backlit: true);
        AssertHdrEqual(baseImage, Render("Masked", lacquer, masked: true), "Black RGBA must remove the layers");
        Different("coat and sheen", baseImage, coat);
        Different("brushing axis", horizontal, vertical);
        Different("film thickness", pearl, Render("Interference", film, filmNm: 555f));
        Different("absorption", amber, Render("Clear", sheet, backlit: true));

        if (Environment.GetEnvironmentVariable("AIBOU_CREATIVE_CAPTURES") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            Half[][] images = [baseImage, coat, horizontal, vertical, pearl, amber];
            var display = new PhysicalImagingSettings
            {
                ExposureSource = PhysicalExposureSource.Manual, FNumber = 1.4, Iso = 100, ExposureTimeSeconds = 1d / 30d,
                DisplayTransform = PhysicalDisplayTransform.AgX
            };
            const int rowSize = CellSize * 4;
            byte[] pixels = new byte[CellSize * rowSize * images.Length];
            for (int i = 0; i < images.Length; i++)
            {
                byte[] tile = display.TransformForPng(images[i], CellSize, CellSize);
                for (int y = 0; y < CellSize; y++)
                {
                    tile.AsSpan(y * rowSize, rowSize).CopyTo(pixels.AsSpan(((i / 3 * CellSize + y) * 3 + i % 3) * rowSize));
                }
            }
            new GameTestFrameCapture(CellSize * 3, CellSize * 2, pixels)
                .SavePng(Path.Combine(directory, $"physical-materials-{backend}.png"));
        }
        if (device is Aibou.Rhi.Vulkan.VulkanRhiDevice vulkan)
        {
            Assert.Equal(0, vulkan.ValidationErrorCount);
        }
    }

    [Theory]
    [InlineData("d3d12")]
    [InlineData("vulkan")]
    public void PrincipledSphereModes_ProduceControlledHdrResponses(string backend)
    {
        (bool available, string detail) = PrismGpuFixture.ProbeBackend(backend);
        if (!available)
        {
            throw Xunit.Sdk.SkipException.ForSkip($"{backend} unavailable: {detail}");
        }

        using IAibouHost host = PrismGpuFixture.CreateHost(backend, (uint)Width, (uint)Height);
        host.Start();
        RendererSubsystem renderer = host.Services.GetRequiredService<RendererSubsystem>();
        ContentManager content = host.Services.GetRequiredService<ContentManager>();
        IRhiDevice device = host.Services.GetRequiredService<IRhiDevice>();
        PrismGpuFixture.ConfigureCamera(renderer, (uint)Width, (uint)Height, distance: 4.6f);
        PrismGpuFixture.ConfigurePhysicalImaging(renderer);
        Vector3 key = Vector3.Normalize(new Vector3(-0.65f, -0.4f, -1f));
        renderer.Scene.SunLight = new DirectionalLight
        {
            Direction = key,
            Color = Vector3.One,
            Intensity = 100f,
            PhotometryMode = LightPhotometryMode.Physical,
            CastsShadows = false
        };
        renderer.Scene.Sky.SkyIntensity = 0f;
        renderer.Scene.Sky.IblIntensity = 0f;

        AssetHandle<AibouMesh> sphere = content.RegisterMesh(PrismGpuFixture.CreateSphere(0.9f));
        uint? instanceId = null;

        Half[] Render(int? mode, float? weight, bool backlit = false)
        {
            if (instanceId is { } previousId)
            {
                renderer.Scene.RemoveInstance(previousId);
            }

            renderer.Scene.SunLight.Direction = backlit ? -key : key;
            AibouMaterial material = new()
            {
                Name = $"Principled-{backend}-{mode?.ToString() ?? "default"}-{weight?.ToString() ?? "default"}",
                Scalars =
                {
                    [MaterialParameterNames.Metallic] = 0f,
                    [MaterialParameterNames.Roughness] = 0.42f
                },
                Vectors =
                {
                    [MaterialParameterNames.BaseColor] = new Vector4(0.72f, 0.28f, 0.12f, 1f)
                }
            };
            if (mode is { } selectedMode)
            {
                material.SetScalar("principledMode", selectedMode);
            }
            if (weight is { } selectedWeight)
            {
                material.SetScalar("principledWeight", selectedWeight);
            }

            AssetHandle<AibouMaterial> handle = content.RegisterMaterial(material);
            instanceId = renderer.Scene.AddInstance(sphere, handle, Matrix4x4.Identity);
            host.RunFrames(3);
            return PrismGpuFixture.Capture(renderer, host).ToArray();
        }

        try
        {
            Half[] defaultStandard = Render(mode: null, weight: null);
            Half[] explicitStandard = Render(mode: 0, weight: 1f);
            AssertHdrEqual(defaultStandard, explicitStandard, "mode 0 must preserve the standard PBR response");

            Half[][] modes = new Half[ModeNames.Length][];
            modes[0] = explicitStandard;
            for (int mode = 1; mode < modes.Length; mode++)
            {
                modes[mode] = Render(mode, weight: null, backlit: mode == 4);
            }

            Half[] coatWithExplicitWeight = Render(mode: 1, weight: 1f);
            AssertHdrEqual(modes[1], coatWithExplicitWeight, "principledWeight must default to 1");
            Half[] zeroWeightCoat = Render(mode: 1, weight: 0f);
            AssertHdrEqual(defaultStandard, zeroWeightCoat, "principledWeight 0 must restore standard PBR");
            Half[] backlitStandard = Render(mode: 0, weight: null, backlit: true);

            string? sheetPath = Environment.GetEnvironmentVariable(ContactSheetEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(sheetPath))
            {
                renderer.Resize(PreviewSize, PreviewSize);
                PrismGpuFixture.ConfigureCamera(renderer, PreviewSize, PreviewSize, distance: 4.6f);
                sphere = content.RegisterMesh(PrismGpuFixture.CreateSphere(0.9f, rings: 128, slices: 192));
                SaveContactSheet(sheetPath, mode => Render(mode, null, backlit: mode == 4));
            }
            for (int mode = 1; mode < modes.Length; mode++)
            {
                double difference = MeanCenterRgbDifference(mode == 4 ? backlitStandard : modes[0], modes[mode], Width, Height);
                output.WriteLine(
                    $"{backend} principled mode {mode} ({ModeNames[mode]}): " +
                    $"center HDR RGB difference from standard={difference:F6}.");
                Assert.True(
                    difference > 0.0001d,
                    $"{backend} mode {mode} ({ModeNames[mode]}) did not change the captured HDR response.");
            }

            if (device is Aibou.Rhi.Vulkan.VulkanRhiDevice vulkan)
            {
                Assert.Equal(0, vulkan.ValidationErrorCount);
            }
        }
        finally
        {
            if (instanceId is { } currentId)
            {
                renderer.Scene.RemoveInstance(currentId);
            }
        }
    }

    private static void AssertHdrEqual(ReadOnlySpan<Half> expected, ReadOnlySpan<Half> actual, string message)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.True(
                Math.Abs((float)expected[i] - (float)actual[i]) <= 0.0001f,
                $"{message}; HDR value {i} differs ({(float)expected[i]:G7} vs {(float)actual[i]:G7}).");
        }
    }

    private static double MeanCenterRgbDifference(
        ReadOnlySpan<Half> left,
        ReadOnlySpan<Half> right,
        int width,
        int height)
    {
        Assert.Equal(left.Length, right.Length);
        int xMin = width / 4;
        int xMax = width - xMin;
        int yMin = height / 4;
        int yMax = height - yMin;
        double difference = 0d;
        int count = 0;
        for (int y = yMin; y < yMax; y++)
        {
            for (int x = xMin; x < xMax; x++)
            {
                int offset = (y * width + x) * 4;
                difference += Math.Abs((float)left[offset] - (float)right[offset]);
                difference += Math.Abs((float)left[offset + 1] - (float)right[offset + 1]);
                difference += Math.Abs((float)left[offset + 2] - (float)right[offset + 2]);
                count += 3;
            }
        }

        return difference / count;
    }

    private const int CellSize = 256;
    private const int SupersampleFactor = 4;
    private const int PreviewSize = CellSize * SupersampleFactor;

    private static void SaveContactSheet(string path, Func<int, Half[]> render)
    {
        const int columns = 5;
        const int cellWidth = CellSize;
        const int cellHeight = CellSize;
        int sheetWidth = columns * cellWidth;
        int sheetHeight = ((ModeNames.Length + columns - 1) / columns) * cellHeight;
        byte[] sheet = new byte[checked(sheetWidth * sheetHeight * 4)];
        var display = new PhysicalImagingSettings
        {
            ExposureSource = PhysicalExposureSource.Manual,
            FNumber = 1.4,
            Iso = 100,
            ExposureTimeSeconds = 1d / 30d,
            DisplayTransform = PhysicalDisplayTransform.AgX
        };

        for (int mode = 0; mode < ModeNames.Length; mode++)
        {
            byte[] source = display.TransformForPng(render(mode), PreviewSize, PreviewSize);
            var tile = GameTestSupersampleResolver.Downsample(
                new GameTestFrameCapture(PreviewSize, PreviewSize, source), SupersampleFactor);
            int originX = (mode % columns) * cellWidth;
            int originY = (mode / columns) * cellHeight;
            for (int y = 0; y < cellHeight; y++)
            {
                tile.RgbaPixels.Slice(y * cellWidth * 4, cellWidth * 4)
                    .CopyTo(sheet.AsSpan(((originY + y) * sheetWidth + originX) * 4, cellWidth * 4));
            }

            DrawModeNumber(sheet, sheetWidth, originX + 4, originY + 4, mode);
        }

        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        new GameTestFrameCapture((uint)sheetWidth, (uint)sheetHeight, sheet).SavePng(path);
    }

    private static void DrawModeNumber(Span<byte> rgba, int width, int x, int y, int number)
    {
        ReadOnlySpan<string> glyphs =
        [
            "111101101101111",
            "010110010010111",
            "111001111100111",
            "111001111001111",
            "101101111001001",
            "111100111001111",
            "111100111101111",
            "111001001001001",
            "111101111101111",
            "111101111001111"
        ];
        string glyph = glyphs[number];
        for (int row = 0; row < 5; row++)
        {
            for (int column = 0; column < 3; column++)
            {
                if (glyph[row * 3 + column] != '1')
                {
                    continue;
                }

                int offset = ((y + row) * width + x + column) * 4;
                rgba[offset] = byte.MaxValue;
                rgba[offset + 1] = byte.MaxValue;
                rgba[offset + 2] = byte.MaxValue;
                rgba[offset + 3] = byte.MaxValue;
            }
        }
    }
}
