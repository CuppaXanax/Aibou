using System.Buffers.Binary;
using System.IO.Compression;
using Aibou.Animation.Vector;
using Aibou.Drawing;
using Xunit;

namespace Aibou.UnitTests;

public sealed class VectorPreviewTests
{
    [Fact]
    public void OnionSkinRendersTintedNeighborsAndCurrentFrameInOrder()
    {
        List<int> renderedFrames = [];
        using MemoryStream png = new();

        VectorPreviewRenderer.WriteOnionSkinPng(
            png,
            frame: 4,
            width: 8,
            height: 8,
            (canvas, frame) =>
            {
                renderedFrames.Add(frame);
                if (frame != 4)
                {
                    canvas.FillRect(new DrawingRect(0, 0, 8, 8), DrawingBrush.Solid(DrawingColor.White));
                }
            },
            new VectorOnionSkinOptions { PreviousFrames = 2, NextFrames = 1, Opacity = 0.3f });

        Assert.Equal([2, 3, 5, 4], renderedFrames);
        byte[] pixels = ReadPng(png.ToArray(), 8, 8);
        Assert.True(pixels[3] > 0);
        Assert.NotEqual(pixels[0], pixels[2]);
    }

    [Fact]
    public void OnionTintAlphaMultipliesTheTintedExposureOpacity()
    {
        using MemoryStream png = new();

        VectorPreviewRenderer.WriteOnionSkinPng(
            png,
            frame: 1,
            width: 1,
            height: 1,
            (canvas, frame) =>
            {
                if (frame == 0)
                {
                    canvas.FillRect(new DrawingRect(0, 0, 1, 1),
                        DrawingBrush.Solid(new DrawingColor(1, 1, 1, 0.5f)));
                }
            },
            new VectorOnionSkinOptions
            {
                PreviousFrames = 1,
                NextFrames = 0,
                Opacity = 0.5f,
                PreviousTint = new DrawingColor(1, 0, 0, 0.4f)
            });

        byte[] pixels = ReadPng(png.ToArray(), 1, 1);
        Assert.InRange(pixels[3], (byte)25, (byte)27);
        Assert.Equal(new byte[] { 255, 0, 0 }, pixels[..3]);
    }

    [Fact]
    public void ContactSheetWritesRequestedGridAndFrames()
    {
        List<int> renderedFrames = [];
        using MemoryStream png = new();

        VectorPreviewRenderer.WriteContactSheetPng(
            png,
            [1, 3, 5],
            (canvas, frame) =>
            {
                renderedFrames.Add(frame);
                canvas.FillRect(new DrawingRect(0, 0, 8, 4), DrawingBrush.Solid(DrawingColor.Red));
            },
            new VectorContactSheetOptions { Columns = 2, CellWidth = 8, CellHeight = 4, Spacing = 1 });

        Assert.Equal([1, 3, 5], renderedFrames);
        byte[] pixels = ReadPng(png.ToArray(), 19, 11);
        int firstCellPixel = (1 * 19 + 1) * 4;
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, pixels[firstCellPixel..(firstCellPixel + 4)]);
    }

    [Fact]
    public void DialogueInspectionBuckets48KhzPcm16MonoSamples()
    {
        byte[] wav = CreateWav([0, 16384, short.MinValue, short.MaxValue]);

        VectorDialogueWaveform waveform = VectorDialogueWaveform.Inspect(wav, bucketCount: 2);

        Assert.Equal(48_000, waveform.SampleRate);
        Assert.Equal(4, waveform.SampleCount);
        Assert.Equal(4 / 48_000d, waveform.DurationSeconds, 10);
        Assert.Equal(new VectorWaveformBucket(0, 16384 / 32767f, (float)Math.Sqrt(Math.Pow(16384 / 32767d, 2) / 2)), waveform.Buckets[0]);
        Assert.Equal(new VectorWaveformBucket(-1, 1, (float)Math.Sqrt(1)), waveform.Buckets[1]);
    }

    [Fact]
    public void DialogueInspectionRejectsNon48KhzInput()
    {
        byte[] wav = CreateWav([1, 2], sampleRate: 44_100);

        Assert.Throws<NotSupportedException>(() => VectorDialogueWaveform.Inspect(wav, bucketCount: 1));
    }

    private static byte[] ReadPng(byte[] bytes, int expectedWidth, int expectedHeight)
    {
        Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, bytes[..8]);
        Assert.Equal(expectedWidth, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16, 4)));
        Assert.Equal(expectedHeight, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20, 4)));
        using MemoryStream compressed = new();
        int offset = 8;
        while (offset + 12 <= bytes.Length)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(offset, 4));
            ReadOnlySpan<byte> type = bytes.AsSpan(offset + 4, 4);
            Assert.InRange(length, 0, bytes.Length - offset - 12);
            if (type.SequenceEqual("IDAT"u8))
            {
                compressed.Write(bytes.AsSpan(offset + 8, length));
            }
            else if (type.SequenceEqual("IEND"u8))
            {
                break;
            }

            offset += 12 + length;
        }

        compressed.Position = 0;
        using ZLibStream zlib = new(compressed, CompressionMode.Decompress);
        using MemoryStream raw = new();
        zlib.CopyTo(raw);
        byte[] scanlines = raw.ToArray();
        Assert.Equal((expectedWidth * 4 + 1) * expectedHeight, scanlines.Length);
        for (int y = 0; y < expectedHeight; y++)
        {
            Assert.Equal(0, scanlines[y * (expectedWidth * 4 + 1)]);
        }

        byte[] pixels = new byte[expectedWidth * expectedHeight * 4];
        for (int y = 0; y < expectedHeight; y++)
        {
            scanlines.AsSpan(y * (expectedWidth * 4 + 1) + 1, expectedWidth * 4)
                .CopyTo(pixels.AsSpan(y * expectedWidth * 4));
        }

        return pixels;
    }

    private static byte[] CreateWav(short[] samples, int sampleRate = 48_000)
    {
        byte[] wav = new byte[44 + samples.Length * 2];
        "RIFF"u8.CopyTo(wav);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4), wav.Length - 8);
        "WAVEfmt "u8.CopyTo(wav.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28), sampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32), 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34), 16);
        "data"u8.CopyTo(wav.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40), samples.Length * 2);
        for (int i = 0; i < samples.Length; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(44 + i * 2), samples[i]);
        }

        return wav;
    }
}
