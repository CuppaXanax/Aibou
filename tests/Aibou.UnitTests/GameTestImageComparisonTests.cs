using Aibou.GameTest;
using Aibou.GameTest.Rendering;
using Xunit;

namespace Aibou.UnitTests;

public sealed class GameTestImageComparisonTests
{
    [Fact]
    public void Png_RoundTripsRgbaAndDecodesFilteredRgbRows()
    {
        GameTestFrameCapture source = Gradient(13, 9, seed: 3);
        using var stream = new MemoryStream();
        source.WritePng(stream, forceOpaqueAlpha: false);
        stream.Position = 0;
        GameTestFrameCapture decoded = GameTestFrameCapture.ReadPng(stream);
        Assert.Equal(source.Width, decoded.Width);
        Assert.Equal(source.RgbaPixels.ToArray(), decoded.RgbaPixels.ToArray());

        // 2x1 RGB image: row 0 uses Sub (left), row 1 uses Paeth, exercising the unfilter path the encoder never emits.
        byte[] raw = [1, 10, 20, 30, 5, 5, 5, 4, 1, 1, 1, 7, 7, 7];
        GameTestFrameCapture rgb = GameTestFrameCapture.ReadPng(new MemoryStream(BuildPng(2, 2, colorType: 2, raw)));
        Assert.Equal(
            [10, 20, 30, 255, 15, 25, 35, 255, 11, 21, 31, 255, 22, 32, 42, 255],
            rgb.RgbaPixels.ToArray());

        Assert.Throws<InvalidDataException>(() => GameTestFrameCapture.ReadPng(new MemoryStream(new byte[16])));
    }

    [Fact]
    public void Metrics_AreZeroForIdenticalImagesAndGrowWithError()
    {
        GameTestFrameCapture a = Gradient(32, 24, seed: 1);
        GameTestImageDifference same = GameTestImageComparison.Compare(a, a);
        Assert.Equal(0d, same.RootMeanSquareError);
        Assert.Equal(1d, same.StructuralSimilarity, 9);
        Assert.Equal(0, same.ChangedPixels);

        GameTestFrameCapture shifted = Offset(a, 10);
        GameTestImageDifference small = GameTestImageComparison.Compare(a, shifted);
        Assert.Equal(10d, small.RootMeanSquareError, 6);
        Assert.Equal(10, small.MaxAbsoluteError);
        Assert.Equal(1d, small.ChangedFraction);
        Assert.True(small.StructuralSimilarity > 0.95, small.ToString());

        GameTestImageDifference unrelated = GameTestImageComparison.Compare(a, Gradient(32, 24, seed: 7));
        Assert.True(unrelated.StructuralSimilarity < small.StructuralSimilarity, unrelated.ToString());
        Assert.Throws<ArgumentException>(() => GameTestImageComparison.Compare(a, Gradient(16, 24, seed: 1)));
    }

    [Fact]
    public void SupersampleResolver_AveragesEdgesInLinearLightAndAcrossSamples()
    {
        // A 2x2 checker of black and white resolves to linear 0.5, i.e. sRGB 188, not the byte average 128.
        byte[] checker = [0, 0, 0, 255, 255, 255, 255, 255, 255, 255, 255, 255, 0, 0, 0, 255];
        GameTestFrameCapture resolved = GameTestSupersampleResolver.Downsample(new GameTestFrameCapture(2, 2, checker), 2);
        Assert.Equal(1u, resolved.Width);
        Assert.Equal(188, resolved.RgbaPixels[0]);
        Assert.Equal(255, resolved.RgbaPixels[3]);

        var jittered = new GameTestSupersampleResolver(1, 1, 1);
        jittered.Add([0, 0, 0, 255]);
        jittered.Add([255, 255, 255, 255]);
        Assert.Equal(2, jittered.SampleCount);
        Assert.Equal(188, jittered.Resolve().RgbaPixels[1]);

        Assert.Throws<ArgumentException>(() => new GameTestSupersampleResolver(3, 2, 2));
        Assert.Throws<InvalidOperationException>(() => new GameTestSupersampleResolver(2, 2, 2).Resolve());
        System.Numerics.Vector2 first = GameTestSupersampleResolver.GetSampleOffset(0);
        Assert.Equal(0f, first.X);
        Assert.Equal(-1f / 6f, first.Y, 5);
    }

    [Fact]
    public void HeatmapAndSheet_MarkOnlyChangedPixels()
    {
        GameTestFrameCapture a = Gradient(8, 8, seed: 2);
        byte[] changed = a.RgbaPixels.ToArray();
        changed[0] = (byte)(changed[0] ^ 0xFF);
        GameTestFrameCapture b = new(8, 8, changed);
        GameTestFrameCapture heat = GameTestImageComparison.CreateDifferenceHeatmap(a, b);
        Assert.Equal(255, heat.RgbaPixels[0]);
        Assert.Equal(heat.RgbaPixels[4], heat.RgbaPixels[5]);
        Assert.Equal(heat.RgbaPixels[5], heat.RgbaPixels[6]);

        GameTestFrameCapture sheet = GameTestImageComparison.CreateSheet(a, b, heat);
        Assert.Equal(24u, sheet.Width);
        Assert.Equal(8u, sheet.Height);
        Assert.Equal(changed[0], sheet.RgbaPixels[8 * 4]);
    }

    [Fact]
    public void GoldenImage_RecordsOnUpdatePassesWithinToleranceAndWritesDiffArtifactsOnMismatch()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "golden-tests", Guid.NewGuid().ToString("N"));
        string golden = Path.Combine(root, "goldens", "face.png");
        string artifacts = Path.Combine(root, "artifacts");
        try
        {
            GameTestFrameCapture a = Gradient(16, 16, seed: 5);
            var missing = Assert.Throws<GameTestFailureException>(() =>
                GameTestGoldenImage.AssertMatches(a, golden, artifacts, 1, 0.99, update: false));
            Assert.Contains(GameTestGoldenImage.UpdateEnvironmentVariable, missing.Message, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(artifacts, "face.actual.png")));

            Assert.Null(GameTestGoldenImage.AssertMatches(a, golden, artifacts, 1, 0.99, update: true));
            Assert.True(File.Exists(golden));
            GameTestImageDifference? pass = GameTestGoldenImage.AssertMatches(Offset(a, 1), golden, artifacts, 1.5, 0.99, update: false);
            Assert.NotNull(pass);
            Assert.Equal(1d, pass.RootMeanSquareError, 6);

            var mismatch = Assert.Throws<GameTestFailureException>(() =>
                GameTestGoldenImage.AssertMatches(Offset(a, 40), golden, artifacts, 1.5, 0.99, update: false));
            Assert.Contains("RMSE 40.000", mismatch.Message, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(artifacts, "face.diff.png")));
            Assert.True(File.Exists(Path.Combine(artifacts, "face.expected.png")));
            Assert.Equal(48u, GameTestFrameCapture.LoadPng(Path.Combine(artifacts, "face.sheet.png")).Width);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static GameTestFrameCapture Gradient(uint width, uint height, int seed)
    {
        byte[] rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int o = (int)((y * width) + x) * 4;
                rgba[o] = (byte)(64 + ((x * 7 * seed) % 128));
                rgba[o + 1] = (byte)(64 + ((y * 11 + seed * 13) % 128));
                rgba[o + 2] = (byte)(64 + (((x + y) * 5 * seed) % 128));
                rgba[o + 3] = (byte)(200 + x % 50);
            }
        }

        return new GameTestFrameCapture(width, height, rgba);
    }

    private static GameTestFrameCapture Offset(GameTestFrameCapture capture, int delta)
    {
        byte[] rgba = capture.RgbaPixels.ToArray();
        for (int i = 0; i < rgba.Length; i++)
        {
            if (i % 4 != 3)
            {
                rgba[i] = (byte)Math.Clamp(rgba[i] + delta, 0, 255);
            }
        }

        return new GameTestFrameCapture(capture.Width, capture.Height, rgba);
    }

    private static byte[] BuildPng(uint width, uint height, byte colorType, byte[] filteredRows)
    {
        using var output = new MemoryStream();
        output.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        byte[] ihdr = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(ihdr, width);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8;
        ihdr[9] = colorType;
        WriteChunk(output, "IHDR"u8, ihdr);
        using var compressed = new MemoryStream();
        using (var zlib = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(filteredRows);
        }

        WriteChunk(output, "IDAT"u8, compressed.ToArray());
        WriteChunk(output, "IEND"u8, []);
        return output.ToArray();
    }

    private static void WriteChunk(Stream stream, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        byte[] length = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(length, (uint)data.Length);
        stream.Write(length);
        stream.Write(type);
        stream.Write(data);
        byte[] typed = [.. type, .. data];
        byte[] crc = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(typed));
        stream.Write(crc);
    }

    private static uint Crc32(ReadOnlySpan<byte> bytes)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte b in bytes)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++)
            {
                crc = (crc & 1u) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
        }

        return ~crc;
    }
}
