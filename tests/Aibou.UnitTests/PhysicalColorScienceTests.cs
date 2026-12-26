using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using Aibou.Cinematics.Movie;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.Rendering.Shaders.BuiltIn;
using Aibou.Rendering.Shaders.Modules;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PhysicalColorScienceTests
{
    [Fact]
    public void PhysicalColorShaderModule_GeneratesHlslAndWgslTransforms()
    {
        GeneratedShaderModule module = PhysicalColorShaderModule.Module;
        string hlsl = module.GetArtifact(ShaderLanguage.Hlsl)!.Source;
        string wgsl = module.GetArtifact(ShaderLanguage.Wgsl)!.Source;

        Assert.Contains("ApplyExposureWhiteBalance", hlsl, StringComparison.Ordinal);
        Assert.Contains("ApplyDisplayTransform", hlsl, StringComparison.Ordinal);
        Assert.Contains("EncodeDisplayOutput", hlsl, StringComparison.Ordinal);
        Assert.Contains("ApplyExposureWhiteBalance", wgsl, StringComparison.Ordinal);
        Assert.Contains("ApplyDisplayTransform", wgsl, StringComparison.Ordinal);
        Assert.Contains("EncodeDisplayOutput", wgsl, StringComparison.Ordinal);
    }

    [Fact]
    public void PostProcessShader_IntegratesLocalExposureGradeLutAndSingleSignalEncoding()
    {
        GeneratedShaderModule module = PostProcessShader.Module;
        string hlsl = module.GetArtifact(ShaderLanguage.Hlsl)!.Source;
        string wgsl = module.GetArtifact(ShaderLanguage.Wgsl)!.Source;

        foreach (string source in new[] { hlsl, wgsl })
        {
            Assert.Contains("ProcessPhysicalColor", source, StringComparison.Ordinal);
            Assert.Contains("LocalExposureGain", source, StringComparison.Ordinal);
            Assert.Contains("SamplePhysicalGradeLut", source, StringComparison.Ordinal);
            Assert.Contains("EncodeDisplayOutput", source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void PhysicalGradeLut_BakesFullSceneLinearRangeIntoHalfFloatAtlas()
    {
        var grade = new PhysicalColorGrade { Gain = new Vector3(2f, 1f, 1f) };
        Half[] pixels = PhysicalColorGradeLut.BuildPixels(grade);

        Assert.Equal(PhysicalColorGradeLut.Width * PhysicalColorGradeLut.Height * 4, pixels.Length);
        Assert.False(PhysicalColorGradeLut.IsIdentity(grade));
        int middleRed = 15 * 4;
        Assert.True(pixels[middleRed] > pixels[middleRed + 1]);
        Assert.Equal((Half)1f, pixels[middleRed + 3]);
    }

    [Fact]
    public void TransferFunctionsAndWideGamutPrimaries_RoundTripNumerically()
    {
        float linear = PhysicalColorScience.DecodeTransfer(0.5f, PhysicalTransferFunction.Srgb);
        Assert.Equal(0.21404114f, linear, 6);
        Assert.Equal(0.5f, PhysicalColorScience.EncodeTransfer(linear, PhysicalTransferFunction.Srgb), 6);

        float pq100Nits = PhysicalColorScience.EncodeTransfer(100f, PhysicalTransferFunction.Pq, 1f);
        Assert.Equal(0.508078f, pq100Nits, 5);
        Assert.Equal(100f, PhysicalColorScience.DecodeTransfer(pq100Nits, PhysicalTransferFunction.Pq, 1f), 2);

        Vector3 p3Red = PhysicalColorScience.ConvertPrimaries(Vector3.UnitX,
            PhysicalColorPrimaries.DisplayP3, PhysicalColorPrimaries.Rec709);
        Assert.Equal(1.22494f, p3Red.X, 4);
        Assert.Equal(-0.04206f, p3Red.Y, 4);
        Assert.Equal(-0.01964f, p3Red.Z, 4);

        var rec2020 = new PhysicalColorEncoding
        {
            Primaries = PhysicalColorPrimaries.Rec2020,
            TransferFunction = PhysicalTransferFunction.Linear
        };
        Vector3 source = new(0.25f, 0.5f, 0.75f);
        Vector3 roundTrip = PhysicalColorScience.EncodeFromWorkingLinear(
            PhysicalColorScience.DecodeToWorkingLinear(source, rec2020), rec2020);
        Assert.InRange(Vector3.Distance(source, roundTrip), 0f, 0.0001f);
    }

    [Fact]
    public void Grade_CombinesCurvesMixersLiftGammaGainAndSelectiveHue()
    {
        var grade = new PhysicalColorGrade
        {
            Lift = new Vector3(0.1f, 0f, 0f),
            Gain = new Vector3(2f, 1f, 1f),
            RedCurve = [new PhysicalCurvePoint(0f, 0f), new PhysicalCurvePoint(1f, 0.5f)],
            SelectiveGrades =
            [
                new PhysicalSelectiveGrade
                {
                    HueDegrees = 0f,
                    HueWidthDegrees = 10f,
                    MinimumSaturation = 0.9f,
                    Offset = new Vector3(0f, 0.25f, 0f)
                }
            ]
        };

        Vector3 graded = grade.Apply(new Vector3(0.5f, 0f, 0f));

        Assert.InRange(graded.X, 0.499f, 0.501f);
        Assert.InRange(graded.Y, 0.249f, 0.251f);
        Assert.InRange(graded.Z, -0.001f, 0.001f);
        var invalid = new PhysicalColorGrade { Gamma = new Vector3(1f, 0f, 1f) };
        Assert.Throws<ArgumentOutOfRangeException>(invalid.Validate);
    }

    [Fact]
    public void OutputSelection_FallsBackAcrossHdr10ScRgbAndSdrCapabilities()
    {
        var hdrMonitor = new PhysicalDisplayCapabilities(true, false, true, 600f);
        Assert.Equal(PhysicalDisplayOutputMode.ScRgb,
            PhysicalDisplayOutput.SelectMode(PhysicalDisplayOutputMode.Hdr10Pq, hdrMonitor));

        var sdrMonitor = new PhysicalDisplayCapabilities(true, false, false, 100f);
        Assert.Equal(PhysicalDisplayOutputMode.SdrSrgb,
            PhysicalDisplayOutput.SelectMode(PhysicalDisplayOutputMode.Hdr10Pq, sdrMonitor));

        var calibration = new PhysicalDisplayCalibration
        {
            PaperWhiteNits = 203f,
            PeakLuminanceNits = 1000f,
            CalibrationId = "test-display"
        };
        Vector3 scRgb = PhysicalDisplayOutput.Encode(Vector3.One, PhysicalDisplayOutputMode.ScRgb, calibration);
        Assert.Equal(203f / 80f, scRgb.X, 5);

        Vector3 pq = PhysicalDisplayOutput.Encode(Vector3.One, PhysicalDisplayOutputMode.Hdr10Pq, calibration);
        Assert.InRange(pq.X, 0.57f, 0.59f);
        Assert.InRange(pq.Y, 0.57f, 0.59f);
    }

    [Fact]
    public void ProfileJson_RoundTripsControlsAndAppliesIndependentSettingsToScenes()
    {
        var authored = new PhysicalImagingProfile("Wide gamut") { Settings = new PhysicalImagingSettings
        {
            ExposureSource = PhysicalExposureSource.Legacy,
            WhiteBalanceGains = new Vector3(1.1f, 0.9f, 0.8f),
            InputColorEncoding = new PhysicalColorEncoding
            {
                Primaries = PhysicalColorPrimaries.DisplayP3,
                TransferFunction = PhysicalTransferFunction.Srgb,
                ReferenceWhiteNits = 120f
            },
            ColorGrade = new PhysicalColorGrade
            {
                Lift = new Vector3(0.01f, -0.01f, 0f),
                RedCurve = [new PhysicalCurvePoint(0f, 0f), new PhysicalCurvePoint(1f, 0.8f)]
            }
        } };

        PhysicalImagingProfile restored = PhysicalImagingProfile.FromJson(authored.ToJson());
        var first = new RenderScene();
        var second = new RenderScene();
        restored.ApplyTo(first);
        restored.ApplyTo(second);
        first.Imaging!.WhiteBalanceGains = Vector3.One;

        Assert.Equal("Wide gamut", restored.Name);
        Assert.Equal(PhysicalColorPrimaries.DisplayP3, second.Imaging!.InputColorEncoding.Primaries);
        Assert.Equal(new Vector3(1.1f, 0.9f, 0.8f), second.Imaging.WhiteBalanceGains);
        Assert.Equal(new Vector3(0.01f, -0.01f, 0f), second.Imaging.ColorGrade.Lift);
        Assert.Equal(new PhysicalCurvePoint(1f, 0.8f), second.Imaging.ColorGrade.RedCurve[1]);
    }

    [Fact]
    public void OcioCubeLut_ParsesAndTrilinearlySamplesIdentityCube()
    {
        using var reader = new StringReader("""
            TITLE "identity"
            LUT_3D_SIZE 2
            DOMAIN_MIN 0 0 0
            DOMAIN_MAX 1 1 1
            0 0 0
            1 0 0
            0 1 0
            1 1 0
            0 0 1
            1 0 1
            0 1 1
            1 1 1
            """);

        OcioCubeLut lut = OcioCubeLut.Parse(reader);

        Assert.Equal(new Vector3(0.25f, 0.5f, 0.75f), lut.Apply(new Vector3(0.25f, 0.5f, 0.75f)));
    }

    [Fact]
    public void MovieExr_RoundTripsSceneLinearHdrWithoutDisplayEncoding()
    {
        Vector3[] source = [new(0.18f, 1f, 4f)];
        using var stream = new MemoryStream();
        LinearImageExport.WriteExrHalf(stream, source, 1, 1);

        HdrEnvironment decoded = HdrEnvironmentCodec.Import(stream.ToArray());

        Assert.Equal(1, decoded.Width);
        Assert.Equal(1, decoded.Height);
        Assert.Equal(new Vector3((float)(Half)0.18f, 1f, 4f), decoded.Pixels.Span[0]);
    }

    [Fact]
    public void Scopes_ProduceDeterministicHistogramWaveformAndFalseColor()
    {
        Half[] image = [(Half)0.18f, (Half)0.18f, (Half)0.18f, (Half)1f,
            (Half)4f, (Half)4f, (Half)4f, (Half)1f];
        int[] histogram = new int[64];
        int[] waveform = new int[2 * 16];

        Assert.Equal(2, PhysicalScopes.BuildLuminanceHistogram(image, histogram));
        PhysicalScopes.BuildLuminanceWaveform(image, 2, 1, waveform, 16);
        Assert.Equal(2, histogram.Sum());
        Assert.Equal(2, waveform.Sum());
        Assert.Equal(new Vector3(0f, 0f, 0.25f), PhysicalScopes.FalseColor(Vector3.Zero));
        Assert.Equal(Vector3.One, PhysicalScopes.FalseColor(new Vector3(512f)));
    }

    [Fact]
    public void NeutralCpuTransform_PreservesLinearAlphaAndAllocatesNoSteadyStateMemory()
    {
        var settings = new PhysicalImagingSettings
        {
            ExposureSource = PhysicalExposureSource.Legacy,
            DisplayTransform = PhysicalDisplayTransform.Linear
        };
        float[] rgba = [0.25f, 0.5f, 0.75f, 0.37f];
        PhysicalColorPipeline.TransformToDisplayLinear(rgba, 1, 1, settings);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long before = GC.GetAllocatedBytesForCurrentThread();

        PhysicalColorPipeline.TransformToDisplayLinear(rgba, 1, 1, settings);

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(0.25f, rgba[0]);
        Assert.Equal(0.5f, rgba[1]);
        Assert.Equal(0.75f, rgba[2]);
        Assert.Equal(0.37f, rgba[3]);
    }

    [Fact]
    public void TaggedInputAndLocalExposure_AreAppliedBeforeTheDisplayCurve()
    {
        var tagged = new PhysicalImagingSettings
        {
            ExposureSource = PhysicalExposureSource.Legacy,
            DisplayTransform = PhysicalDisplayTransform.Linear,
            InputColorEncoding = new PhysicalColorEncoding
            {
                Primaries = PhysicalColorPrimaries.Rec709,
                TransferFunction = PhysicalTransferFunction.Srgb
            }
        };
        float[] srgb = [0.5f, 0.5f, 0.5f, 1f];
        PhysicalColorPipeline.TransformToDisplayLinear(srgb, 1, 1, tagged);
        Assert.Equal(0.21404114f, srgb[0], 6);

        tagged.InputColorEncoding = PhysicalColorEncoding.SceneLinearRec709;
        tagged.LocalExposureStrength = 1f;
        tagged.LocalExposureRadiusPixels = 0;
        float[] uneven = [0.01f, 0.01f, 0.01f, 1f, 1f, 1f, 1f, 1f];
        PhysicalColorPipeline.TransformToDisplayLinear(uneven, 2, 1, tagged);
        Assert.Equal(0.18f, uneven[0], 4);
        Assert.Equal(0.18f, uneven[4], 4);
    }

    [Fact]
    public void MoviePngCallbackLeavesLinearPixelsForExactlyOneEncoderTransfer()
    {
        var settings = new PhysicalImagingSettings
        {
            ExposureSource = PhysicalExposureSource.Legacy,
            DisplayTransform = PhysicalDisplayTransform.Linear
        };
        float[] rgba = [0.18f, 0.18f, 0.18f, 1f];
        settings.MoviePngDisplayTransform(rgba, 1, 1);
        using var png = new MemoryStream();
        MovieImageWriter.WritePng(png, rgba, 1, 1);

        byte[] pixel = DecodeFirstPngPixel(png.ToArray());

        Assert.Equal((byte)118, pixel[0]);
        Assert.Equal(pixel[0], pixel[1]);
        Assert.Equal(pixel[1], pixel[2]);
        Assert.Equal((byte)255, pixel[3]);
    }

    private static byte[] DecodeFirstPngPixel(byte[] png)
    {
        using var compressed = new MemoryStream();
        for (int offset = 8; offset < png.Length;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(offset, 4));
            ReadOnlySpan<byte> type = png.AsSpan(offset + 4, 4);
            if (type.SequenceEqual("IDAT"u8))
            {
                compressed.Write(png, offset + 8, length);
            }
            offset += 12 + length;
        }
        compressed.Position = 0;
        using var decompressor = new ZLibStream(compressed, CompressionMode.Decompress);
        byte[] raw = new byte[5];
        decompressor.ReadExactly(raw);
        Assert.Equal(0, raw[0]);
        return raw[1..];
    }
}
