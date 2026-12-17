using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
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

    [Fact]
    public void InspectionImageCopiesTightlyPackedRgbaAndRejectsStrides()
    {
        byte[] source = [10, 20, 30, 40, 50, 60, 70, 80];
        VectorInspectionImage image = new(2, 1, source);
        source[0] = 255;

        Assert.Equal(8, image.RowStrideBytes);
        Assert.Equal((byte)10, image.Pixels.Span[0]);
        Assert.Throws<ArgumentException>(() => new VectorInspectionImage(2, 1, [1, 2, 3, 4]));
    }

    [Fact]
    public void ReferenceOverlayHeatmapAndMagnifiedCropUseTopLeftPixels()
    {
        byte[] referencePixels = new byte[2 * 2 * 4];
        byte[] candidatePixels = new byte[referencePixels.Length];
        referencePixels[3] = 255;
        candidatePixels[(1 * 4) + 3] = 255;
        VectorInspectionImage reference = new(2, 2, referencePixels);
        VectorInspectionImage candidate = new(2, 2, candidatePixels);

        VectorInspectionImage overlay = VectorAgentInspection.CreateReferenceOverlay(reference, candidate);
        VectorInspectionImage heatmap = VectorAgentInspection.CreateDifferenceHeatmap(reference, candidate);
        VectorInspectionImage crop = VectorAgentInspection.MagnifyCrop(candidate, 1, 0, 1, 1, 3);

        Assert.Equal(new byte[] { 255, 0, 0, 255 }, overlay.Pixels.Span[..4]);
        Assert.Equal(new byte[] { 0, 255, 255, 255 }, overlay.Pixels.Span.Slice(4, 4));
        Assert.NotEqual(new byte[] { 0, 0, 0, 255 }, heatmap.Pixels.Span[..4].ToArray());
        Assert.Equal(3, crop.Width);
        Assert.Equal(3, crop.Height);
        Assert.All(Enumerable.Range(0, 9), i => Assert.Equal((byte)255, crop.Pixels.Span[i * 4 + 3]));
    }

    [Fact]
    public void ReferenceOverlayMapsOpaqueInkAndTransparentAntialiasingToWhitePaperCoverage()
    {
        VectorInspectionImage opaqueBlackAndWhite = new(2, 1,
        [
            0, 0, 0, 255,
            255, 255, 255, 255
        ]);
        VectorInspectionImage opaqueWhiteAndBlack = new(2, 1,
        [
            255, 255, 255, 255,
            0, 0, 0, 255
        ]);

        VectorInspectionImage mismatch =
            VectorAgentInspection.CreateReferenceOverlay(opaqueBlackAndWhite, opaqueWhiteAndBlack);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, mismatch.Pixels.Span[..4]);
        Assert.Equal(new byte[] { 0, 255, 255, 255 }, mismatch.Pixels.Span.Slice(4, 4));

        VectorInspectionImage alignedBlack = new(1, 1, [0, 0, 0, 255]);
        VectorInspectionImage aligned =
            VectorAgentInspection.CreateReferenceOverlay(alignedBlack, alignedBlack);
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, aligned.Pixels.Span);

        VectorInspectionImage antialiasedBlack = new(1, 1, [0, 0, 0, 128]);
        VectorInspectionImage transparentPaper = new(1, 1, [0, 0, 0, 0]);
        VectorInspectionImage antialiased =
            VectorAgentInspection.CreateReferenceOverlay(antialiasedBlack, transparentPaper);
        Assert.Equal(new byte[] { 255, 0, 0, 128 }, antialiased.Pixels.Span);
    }

    [Fact]
    public void SilhouetteMetricsCompareForegroundAndBounds()
    {
        byte[] beforePixels = new byte[3 * 2 * 4];
        byte[] afterPixels = new byte[beforePixels.Length];
        beforePixels[(0 * 3 + 0) * 4 + 3] = 255;
        beforePixels[(0 * 3 + 1) * 4 + 3] = 255;
        afterPixels[(0 * 3 + 1) * 4 + 3] = 255;
        afterPixels[(0 * 3 + 2) * 4 + 3] = 255;
        VectorInspectionImage before = new(3, 2, beforePixels);
        VectorInspectionImage after = new(3, 2, afterPixels);

        VectorSilhouetteComparison comparison = VectorAgentInspection.CompareSilhouettes(before, after);

        Assert.Equal(2, comparison.Reference.ForegroundPixels);
        Assert.Equal(new DrawingRect(0, 0, 2, 1), comparison.Reference.Bounds);
        Assert.Equal(1d / 3, comparison.IntersectionOverUnion, 6);
        Assert.Equal(2, comparison.SymmetricDifferencePixels);
        Assert.Equal(new Vector2(2, 0.5f), comparison.Candidate.Centroid);
    }

    [Fact]
    public void PathAnnotationsExposeAnchorsControlsAndTemporalDiscontinuities()
    {
        DrawingPath first = new DrawingPathBuilder()
            .MoveTo(new Vector2(1, 1))
            .CubicTo(new Vector2(2, 1), new Vector2(2, 3), new Vector2(4, 3))
            .Close()
            .Build();
        DrawingPath second = new DrawingPathBuilder()
            .MoveTo(new Vector2(2, 1))
            .CubicTo(new Vector2(3, 1), new Vector2(3, 3), new Vector2(5, 3))
            .Close()
            .Build();
        DrawingPath third = new DrawingPathBuilder()
            .MoveTo(new Vector2(4, 1))
            .CubicTo(new Vector2(5, 1), new Vector2(5, 3), new Vector2(7, 3))
            .Close()
            .Build();
        IReadOnlyList<VectorPathPoint> points = VectorAgentInspection.GetPathPoints(first);
        VectorInspectionImage source = new(8, 6, new byte[8 * 6 * 4]);

        VectorInspectionImage annotated = VectorAgentInspection.AnnotatePath(source, first);
        VectorPathSequenceDiagnostics smooth = VectorAgentInspection.AnalyzePathSequence([first, second, third]);
        VectorPathSequenceDiagnostics discontinuous = VectorAgentInspection.AnalyzePathSequence(
            [first, second, DrawingPath.CreatePolygon([new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1)])]);
        DrawingPath pointContour = new DrawingPathBuilder().MoveTo(Vector2.Zero).Close().Build();
        VectorPathSequenceDiagnostics pointContourSequence =
            VectorAgentInspection.AnalyzePathSequence([pointContour, pointContour]);

        Assert.Equal(
            [VectorPathPointKind.Anchor, VectorPathPointKind.Control, VectorPathPointKind.Control, VectorPathPointKind.Anchor],
            points.Select(point => point.Kind));
        Assert.Contains(annotated.Pixels.Span.ToArray(), value => value > 0);
        Assert.Equal(2, smooth.Pairs.Count);
        Assert.Equal(0, smooth.TopologyChangeCount);
        Assert.InRange(smooth.MaximumTemporalJitter, 0.99f, 1.01f);
        Assert.True(discontinuous.TopologyChangeCount > 0);
        Assert.Equal(0, pointContourSequence.Pairs[0].MeanContourDisplacement);
    }

    [Fact]
    public void ChangedFrameRenderingRetainsOnlyChangedImagesAndTemporalDiagnosticsMeasureMotion()
    {
        List<int> rendered = [];
        IReadOnlyList<VectorChangedFrame> changed = VectorAgentInspection.RenderChangedFrames(
            4, 2, [0, 1, 2, 3], (canvas, frame) =>
            {
                rendered.Add(frame);
                if (frame >= 1 && frame < 3)
                {
                    canvas.FillRect(new DrawingRect(1, 0, 1, 1), DrawingBrush.Solid(DrawingColor.White));
                }
            });
        VectorInspectionImage at0 = PixelImage(4, 2, 0);
        VectorInspectionImage at1 = PixelImage(4, 2, 1);
        VectorInspectionImage at3 = PixelImage(4, 2, 3);
        VectorImageSequenceDiagnostics motion = VectorAgentInspection.AnalyzeRenderedSequence(
            [0, 1, 2], frame => frame switch { 0 => at0, 1 => at1, _ => at3 });

        Assert.Equal([0, 1, 2, 3], rendered);
        Assert.Equal([0, 1, 3], changed.Select(item => item.Frame));
        Assert.Equal(1, changed[1].ChangedPixelCount);
        Assert.Equal(1, changed[2].ChangedPixelCount);
        Assert.Equal(2, motion.Pairs.Count);
        Assert.Equal(1, motion.Pairs[0].CentroidDisplacement);
        Assert.Equal(1, motion.Pairs[1].TemporalJitter);
    }

    [Fact]
    public void ChangedFrameDirtySelectionNeverRendersUnselectedFrames()
    {
        List<int> rendered = [];
        IReadOnlyList<VectorChangedFrame> changed = VectorAgentInspection.RenderChangedFrames(
            4, 1, [0, 1, 2, 3], new HashSet<int> { 1, 3 }, (canvas, frame) =>
            {
                rendered.Add(frame);
                canvas.FillRect(new DrawingRect(frame, 0, 1, 1), DrawingBrush.Solid(DrawingColor.White));
            });

        Assert.Equal([1, 3], rendered);
        Assert.Equal([1, 3], changed.Select(item => item.Frame));
        Assert.Equal(4, changed[0].ChangedPixelCount);
        Assert.Equal(2, changed[1].ChangedPixelCount);
    }

    private static VectorInspectionImage PixelImage(int width, int height, int x)
    {
        byte[] pixels = new byte[width * height * 4];
        pixels[(x * 4) + 3] = 255;
        return new VectorInspectionImage(width, height, pixels);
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
