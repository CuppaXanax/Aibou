using System.Numerics;
using System.Text;
using Aibou.Audio.Mixing;
using Aibou.Cinematics.Movie;
using Aibou.Core.Time;
using Aibou.Rendering.Lighting;
using Xunit;

namespace Aibou.UnitTests;

public sealed class HdrEnvironmentTests
{
    [Fact]
    public void RadianceRleImport_PreservesNorthFirstAndPositiveXOrientation()
    {
        byte[] fixture = CreateRadianceRleFixture();

        HdrEnvironment environment = HdrEnvironmentCodec.Import(fixture);

        Assert.Equal(8, environment.Width);
        Assert.Equal(2, environment.Height);
        Assert.Equal(new Vector3(16, 32, 64), environment.Pixels.Span[0]);
        Assert.Equal(new Vector3(23, 39, 71), environment.Pixels.Span[7]);
        Assert.Equal(new Vector3(80, 96, 112), environment.Pixels.Span[8]);
    }

    [Fact]
    public void OpenExrHalfImport_UsesMovieScanlineChannelLayoutAndNorthFirstRows()
    {
        HdrEnvironment environment = HdrEnvironmentCodec.Import(CreateOpenExrHalfFixture(compression: 0));

        Assert.Equal(2, environment.Width);
        Assert.Equal(2, environment.Height);
        Assert.Equal(new Vector3(1, 2, 3), environment.Pixels.Span[0]);
        Assert.Equal(new Vector3(2, 3, 4), environment.Pixels.Span[1]);
        Assert.Equal(new Vector3(4, 5, 6), environment.Pixels.Span[2]);
        Assert.Equal(new Vector3(5, 6, 7), environment.Pixels.Span[3]);
    }

    [Fact]
    public async Task MovieExporterHalfExr_ImportsThroughEnvironmentCodec()
    {
        string output = Path.Combine(
            AppContext.BaseDirectory,
            "hdr-exr-roundtrip-" + Guid.NewGuid().ToString("N"));
        Half[] rgba =
        [
            (Half)1, (Half)2, (Half)3, (Half)1,
            (Half)2, (Half)3, (Half)4, (Half)1,
            (Half)4, (Half)5, (Half)6, (Half)1,
            (Half)5, (Half)6, (Half)7, (Half)1,
        ];
        var evaluator = new CallbackMovieSampleEvaluator((_, _, _, _) =>
            ValueTask.FromResult<ReadOnlyMemory<Half>>(rgba));
        var options = new MovieExportOptions
        {
            OutputDirectory = output,
            SequenceFingerprint = "hdr-environment-exr-roundtrip",
            AudioFingerprint = "silent",
            Width = 2,
            Height = 2,
            FrameRate = new FrameRate(24),
            FrameCount = 1,
            ImageFormat = MovieImageFormat.OpenExrHalf,
        };

        try
        {
            MovieExportResult result = await new MovieExporter(evaluator, new AudioMixer()).ExportAsync(options);
            HdrEnvironment environment = HdrEnvironmentCodec.Import(File.ReadAllBytes(result.FramePaths[0]));

            Assert.Equal(new Vector3(1, 2, 3), environment.Pixels.Span[0]);
            Assert.Equal(new Vector3(2, 3, 4), environment.Pixels.Span[1]);
            Assert.Equal(new Vector3(4, 5, 6), environment.Pixels.Span[2]);
            Assert.Equal(new Vector3(5, 6, 7), environment.Pixels.Span[3]);
        }
        finally
        {
            if (Directory.Exists(output))
            {
                Directory.Delete(output, recursive: true);
            }
        }
    }

    [Fact]
    public void CookedEnvironment_RoundTripsAndEncodesDeterministically()
    {
        HdrEnvironment imported = HdrEnvironmentCodec.Import(CreateOpenExrHalfFixture(compression: 0));

        byte[] first = HdrEnvironmentCodec.Cook(imported);
        byte[] second = HdrEnvironmentCodec.Cook(imported);
        HdrEnvironment loaded = HdrEnvironmentCodec.LoadCooked(first);

        Assert.Equal(first, second);
        Assert.Equal(imported.Width, loaded.Width);
        Assert.Equal(imported.Height, loaded.Height);
        Assert.Equal(imported.Pixels.ToArray(), loaded.Pixels.ToArray());
    }

    [Fact]
    public void ImportReportsUnsupportedExrCompression()
    {
        bool imported = HdrEnvironmentCodec.TryImport(
            CreateOpenExrHalfFixture(compression: 3),
            out HdrEnvironment? environment,
            out string? diagnostic);

        Assert.False(imported);
        Assert.Null(environment);
        Assert.Contains("compression", diagnostic, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("3", diagnostic);
    }

    [Fact]
    public void ImportReportsNonRec709RadiancePrimaries()
    {
        byte[] fixture = CreateRadianceRleFixture(
            "0.67 0.33 0.30 0.60 0.15 0.06 0.3127 0.3290");

        bool imported = HdrEnvironmentCodec.TryImport(
            fixture,
            out HdrEnvironment? environment,
            out string? diagnostic);

        Assert.False(imported);
        Assert.Null(environment);
        Assert.Contains("PRIMARIES", diagnostic, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Rec.709", diagnostic);
    }

    [Fact]
    public void ImportReportsNonRec709OpenExrChromaticities()
    {
        byte[] fixture = CreateOpenExrHalfFixture(
            compression: 0,
            chromaticities: [0.67f, 0.33f, 0.30f, 0.60f, 0.15f, 0.06f, 0.3127f, 0.3290f]);

        bool imported = HdrEnvironmentCodec.TryImport(
            fixture,
            out HdrEnvironment? environment,
            out string? diagnostic);

        Assert.False(imported);
        Assert.Null(environment);
        Assert.Contains("chromaticities", diagnostic, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Rec.709", diagnostic);
    }

    [Fact]
    public void ExplicitRec709ChromaticitiesAreAccepted()
    {
        float[] rec709 = [0.64f, 0.33f, 0.30f, 0.60f, 0.15f, 0.06f, 0.3127f, 0.3290f];

        HdrEnvironment radiance = HdrEnvironmentCodec.Import(
            CreateRadianceRleFixture("0.64 0.33 0.30 0.60 0.15 0.06 0.3127 0.3290"));
        HdrEnvironment openExr = HdrEnvironmentCodec.Import(
            CreateOpenExrHalfFixture(compression: 0, chromaticities: rec709));

        Assert.Equal(new Vector3(16, 32, 64), radiance.Pixels.Span[0]);
        Assert.Equal(new Vector3(1, 2, 3), openExr.Pixels.Span[0]);
    }

    [Fact]
    public void EnvironmentCopiesPixelsAndRejectsInvalidDimensionsOrNonFiniteData()
    {
        Vector3[] pixels = [new(1, 2, 3)];
        var environment = new HdrEnvironment(1, 1, pixels);
        pixels[0] = Vector3.Zero;

        Assert.Equal(new Vector3(1, 2, 3), environment.Pixels.Span[0]);
        Assert.Throws<ArgumentOutOfRangeException>(() => new HdrEnvironment(0, 1, [Vector3.Zero]));
        Assert.Throws<ArgumentException>(() => new HdrEnvironment(1, 1, [new Vector3(float.NaN, 0, 0)]));
    }

    private static byte[] CreateRadianceRleFixture(string? primaries = null)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        var header = new StringBuilder("#?RADIANCE\nFORMAT=32-bit_rle_rgbe\n");
        if (primaries is not null)
        {
            header.Append("PRIMARIES=").Append(primaries).Append('\n');
        }

        header.Append("\n-Y 2 +X 8\n");
        writer.Write(Encoding.ASCII.GetBytes(header.ToString()));
        for (int y = 0; y < 2; y++)
        {
            writer.Write(new byte[] { 2, 2, 0, 8 });
            for (int channel = 0; channel < 4; channel++)
            {
                writer.Write((byte)8);
                for (int x = 0; x < 8; x++)
                {
                    writer.Write(channel switch
                    {
                        0 => (byte)(16 + 64 * y + x),
                        1 => (byte)(32 + 64 * y + x),
                        2 => (byte)(64 + 48 * y + x),
                        _ => (byte)136,
                    });
                }
            }
        }

        return stream.ToArray();
    }

    private static byte[] CreateOpenExrHalfFixture(byte compression, float[]? chromaticities = null)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        writer.Write(20000630u);
        writer.Write(2);
        using var channels = new MemoryStream();
        using (var channelWriter = new BinaryWriter(channels, Encoding.ASCII, leaveOpen: true))
        {
            foreach (string channel in new[] { "B", "G", "R", "A" })
            {
                WriteCString(channelWriter, channel);
                channelWriter.Write(1);
                channelWriter.Write((byte)0);
                channelWriter.Write(new byte[3]);
                channelWriter.Write(1);
                channelWriter.Write(1);
            }

            channelWriter.Write((byte)0);
        }

        WriteAttribute(writer, "channels", "chlist", channels.ToArray());
        WriteAttribute(writer, "compression", "compression", [compression]);
        if (chromaticities is not null)
        {
            using var chromaticityBytes = new MemoryStream();
            using (var chromaticityWriter = new BinaryWriter(chromaticityBytes, Encoding.ASCII, leaveOpen: true))
            {
                foreach (float chromaticity in chromaticities)
                {
                    chromaticityWriter.Write(chromaticity);
                }
            }

            WriteAttribute(writer, "chromaticities", "chromaticities", chromaticityBytes.ToArray());
        }

        byte[] dataWindow = new byte[16];
        BitConverter.GetBytes(0).CopyTo(dataWindow, 0);
        BitConverter.GetBytes(0).CopyTo(dataWindow, 4);
        BitConverter.GetBytes(1).CopyTo(dataWindow, 8);
        BitConverter.GetBytes(1).CopyTo(dataWindow, 12);
        WriteAttribute(writer, "dataWindow", "box2i", dataWindow);
        WriteAttribute(writer, "displayWindow", "box2i", dataWindow);
        WriteAttribute(writer, "lineOrder", "lineOrder", [0]);
        WriteAttribute(writer, "pixelAspectRatio", "float", BitConverter.GetBytes(1.0f));
        WriteAttribute(writer, "screenWindowCenter", "v2f", new byte[8]);
        WriteAttribute(writer, "screenWindowWidth", "float", BitConverter.GetBytes(1.0f));
        writer.Write((byte)0);

        long firstChunk = stream.Position + sizeof(long) * 2;
        writer.Write(firstChunk);
        writer.Write(firstChunk + 24);
        for (int y = 0; y < 2; y++)
        {
            writer.Write(y);
            writer.Write(16);
            for (int channel = 0; channel < 4; channel++)
            {
                for (int x = 0; x < 2; x++)
                {
                    float value = channel switch
                    {
                        0 => 3 + 3 * y + x,
                        1 => 2 + 3 * y + x,
                        2 => 1 + 3 * y + x,
                        _ => 1,
                    };
                    writer.Write(BitConverter.HalfToUInt16Bits((Half)value));
                }
            }
        }

        return stream.ToArray();
    }

    private static void WriteAttribute(BinaryWriter writer, string name, string type, byte[] value)
    {
        WriteCString(writer, name);
        WriteCString(writer, type);
        writer.Write(value.Length);
        writer.Write(value);
    }

    private static void WriteCString(BinaryWriter writer, string value)
    {
        writer.Write(Encoding.ASCII.GetBytes(value));
        writer.Write((byte)0);
    }
}
