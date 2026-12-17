using System.Globalization;
using System.Numerics;
using Aibou.Drawing;
using Aibou.Drawing.Software;

namespace Aibou.Animation.Vector;

/// <summary>Pixel and path diagnostics intended for vector-art agent review.</summary>
public static class VectorAgentInspection
{
    private static readonly BasicDrawingTextShaper TextShaper = new();
    private static readonly VectorBuiltinFontFace LabelFont = new();

    /// <summary>Creates a color-coded, white-paper ink overlay: reference ink is red and candidate ink is cyan.</summary>
    /// <remarks>
    /// Inputs must have equal dimensions and use straight-alpha RGBA8 pixels. Each pixel is composited over white
    /// before luminance is converted to ink coverage, so transparent black antialiasing and opaque black/white
    /// pixels have consistent meaning. The output is a transparent overlay whose alpha preserves coverage.
    /// </remarks>
    public static VectorInspectionImage CreateReferenceOverlay(
        VectorInspectionImage reference,
        VectorInspectionImage candidate)
    {
        ValidateMatchingImages(reference, candidate);
        ReadOnlySpan<byte> before = reference.Pixels.Span;
        ReadOnlySpan<byte> after = candidate.Pixels.Span;
        byte[] output = new byte[before.Length];
        for (int i = 0; i < before.Length; i += 4)
        {
            int beforeInk = InkCoverage(before[i], before[i + 1], before[i + 2], before[i + 3]);
            int afterInk = InkCoverage(after[i], after[i + 1], after[i + 2], after[i + 3]);
            int coverage = Math.Max(beforeInk, afterInk);
            if (coverage == 0)
            {
                continue;
            }

            output[i] = (byte)((beforeInk * byte.MaxValue + coverage / 2) / coverage);
            output[i + 1] = (byte)((afterInk * byte.MaxValue + coverage / 2) / coverage);
            output[i + 2] = output[i + 1];
            output[i + 3] = (byte)coverage;
        }
        return new VectorInspectionImage(reference.Width, reference.Height, output);
    }

    /// <summary>Creates a blue-to-cyan-to-yellow-to-red RGBA8 pixel-difference heatmap.</summary>
    public static VectorInspectionImage CreateDifferenceHeatmap(
        VectorInspectionImage reference,
        VectorInspectionImage candidate)
    {
        ValidateMatchingImages(reference, candidate);
        ReadOnlySpan<byte> before = reference.Pixels.Span;
        ReadOnlySpan<byte> after = candidate.Pixels.Span;
        byte[] output = new byte[before.Length];
        for (int i = 0; i < before.Length; i += 4)
        {
            int difference = Math.Max(
                Math.Max(Math.Abs(before[i] - after[i]), Math.Abs(before[i + 1] - after[i + 1])),
                Math.Max(Math.Abs(before[i + 2] - after[i + 2]), Math.Abs(before[i + 3] - after[i + 3])));
            (byte red, byte green, byte blue) = HeatColor(difference);
            output[i] = red;
            output[i + 1] = green;
            output[i + 2] = blue;
            output[i + 3] = byte.MaxValue;
        }

        return new VectorInspectionImage(reference.Width, reference.Height, output);
    }

    /// <summary>Copies and nearest-neighbor magnifies a top-left-origin rectangular pixel crop.</summary>
    public static VectorInspectionImage MagnifyCrop(
        VectorInspectionImage image,
        int x,
        int y,
        int width,
        int height,
        int scale)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentOutOfRangeException.ThrowIfNegative(x);
        ArgumentOutOfRangeException.ThrowIfNegative(y);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(scale);
        if (x > image.Width - width || y > image.Height - height)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The crop must fit inside the source image.");
        }

        int outputWidth = checked(width * scale);
        int outputHeight = checked(height * scale);
        byte[] output = new byte[checked(outputWidth * outputHeight * 4)];
        ReadOnlySpan<byte> source = image.Pixels.Span;
        for (int outputY = 0; outputY < outputHeight; outputY++)
        {
            int sourceY = y + outputY / scale;
            for (int outputX = 0; outputX < outputWidth; outputX++)
            {
                int sourceX = x + outputX / scale;
                source.Slice((sourceY * image.Width + sourceX) * 4, 4)
                    .CopyTo(output.AsSpan((outputY * outputWidth + outputX) * 4, 4));
            }
        }

        return new VectorInspectionImage(outputWidth, outputHeight, output);
    }

    /// <summary>Measures an alpha-thresholded silhouette in pixel units.</summary>
    public static VectorSilhouetteMetrics MeasureSilhouette(
        VectorInspectionImage image,
        byte alphaThreshold = 1)
    {
        ArgumentNullException.ThrowIfNull(image);
        byte[] pixels = image.Pixels.ToArray();
        int count = 0, perimeter = 0, minX = image.Width, minY = image.Height, maxX = -1, maxY = -1;
        double sumX = 0, sumY = 0;
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                if (!IsForeground(x, y))
                {
                    continue;
                }

                count++;
                sumX += x + 0.5;
                sumY += y + 0.5;
                minX = Math.Min(minX, x);
                minY = Math.Min(minY, y);
                maxX = Math.Max(maxX, x);
                maxY = Math.Max(maxY, y);
                if (!IsForeground(x - 1, y))
                {
                    perimeter++;
                }

                if (!IsForeground(x + 1, y))
                {
                    perimeter++;
                }

                if (!IsForeground(x, y - 1))
                {
                    perimeter++;
                }

                if (!IsForeground(x, y + 1))
                {
                    perimeter++;
                }
            }
        }

        Vector2? centroid = count == 0 ? null : new Vector2((float)(sumX / count), (float)(sumY / count));
        DrawingRect? bounds = count == 0 ? null : new DrawingRect(minX, minY, maxX - minX + 1, maxY - minY + 1);
        return new VectorSilhouetteMetrics(count, count / (double)(image.Width * image.Height), centroid, bounds, perimeter);

        bool IsForeground(int x, int y) =>
            x >= 0 && y >= 0 && x < image.Width && y < image.Height &&
            pixels[(y * image.Width + x) * 4 + 3] >= alphaThreshold;
    }

    /// <summary>Compares alpha silhouettes and returns intersection-over-union and boundary statistics.</summary>
    public static VectorSilhouetteComparison CompareSilhouettes(
        VectorInspectionImage reference,
        VectorInspectionImage candidate,
        byte alphaThreshold = 1)
    {
        ValidateMatchingImages(reference, candidate);
        VectorSilhouetteMetrics before = MeasureSilhouette(reference, alphaThreshold);
        VectorSilhouetteMetrics after = MeasureSilhouette(candidate, alphaThreshold);
        ReadOnlySpan<byte> first = reference.Pixels.Span;
        ReadOnlySpan<byte> second = candidate.Pixels.Span;
        int intersection = 0, union = 0;
        for (int i = 3; i < first.Length; i += 4)
        {
            bool a = first[i] >= alphaThreshold, b = second[i] >= alphaThreshold;
            if (a && b)
            {
                intersection++;
            }

            if (a || b)
            {
                union++;
            }
        }

        return new VectorSilhouetteComparison(before, after, intersection, union,
            union == 0 ? 1 : intersection / (double)union, union - intersection);
    }

    /// <summary>Extracts on-curve anchors and Bézier controls in encoded path-point order.</summary>
    public static IReadOnlyList<VectorPathPoint> GetPathPoints(DrawingPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        List<VectorPathPoint> result = [];
        ReadOnlySpan<DrawingPathVerb> verbs = path.Verbs.Span;
        ReadOnlySpan<Vector2> points = path.Points.Span;
        int pointIndex = 0;
        for (int verbIndex = 0; verbIndex < verbs.Length; verbIndex++)
        {
            switch (verbs[verbIndex])
            {
                case DrawingPathVerb.MoveTo:
                case DrawingPathVerb.LineTo:
                    result.Add(new VectorPathPoint(pointIndex, verbIndex, points[pointIndex], VectorPathPointKind.Anchor));
                    pointIndex++;
                    break;
                case DrawingPathVerb.QuadTo:
                    result.Add(new VectorPathPoint(pointIndex, verbIndex, points[pointIndex], VectorPathPointKind.Control));
                    result.Add(new VectorPathPoint(pointIndex + 1, verbIndex, points[pointIndex + 1], VectorPathPointKind.Anchor));
                    pointIndex += 2;
                    break;
                case DrawingPathVerb.CubicTo:
                    result.Add(new VectorPathPoint(pointIndex, verbIndex, points[pointIndex], VectorPathPointKind.Control));
                    result.Add(new VectorPathPoint(pointIndex + 1, verbIndex, points[pointIndex + 1], VectorPathPointKind.Control));
                    result.Add(new VectorPathPoint(pointIndex + 2, verbIndex, points[pointIndex + 2], VectorPathPointKind.Anchor));
                    pointIndex += 3;
                    break;
            }
        }

        return result;
    }

    /// <summary>Draws a path, its control handles, indexed anchors, and control-point markers over an image.</summary>
    /// <param name="image">Source image using top-left pixel coordinates.</param>
    /// <param name="path">Path whose points are expressed in the same coordinate system as the image.</param>
    /// <param name="transform">Optional path-to-image transform; defaults to identity.</param>
    public static VectorInspectionImage AnnotatePath(
        VectorInspectionImage image,
        DrawingPath path,
        Matrix3x2? transform = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(path);
        Matrix3x2 matrix = transform ?? Matrix3x2.Identity;
        ValidateMatrix(matrix);
        DrawingPath placedPath = path.Transform(matrix);
        IReadOnlyList<VectorPathPoint> points = GetPathPoints(placedPath);
        return DrawOverImage(image, canvas =>
        {
            canvas.StrokePath(placedPath, DrawingBrush.Solid(new DrawingColor(0.35f, 1, 0.65f)),
                new DrawingStrokeStyle(1));
            DrawBezierHandles(canvas, placedPath);
            foreach (VectorPathPoint point in points)
            {
                if (!IsFinite(point.Position))
                {
                    continue;
                }

                DrawPoint(canvas, point);
                DrawLabel(canvas, point.Position, point.PointIndex.ToString(CultureInfo.InvariantCulture), DrawingColor.White);
            }
        });
    }

    /// <summary>Draws named landmarks and optional incoming/outgoing control points over an image.</summary>
    /// <remarks>All positions use top-left-origin pixel coordinates.</remarks>
    public static VectorInspectionImage AnnotateLandmarks(
        VectorInspectionImage image,
        IReadOnlyList<VectorInspectionLandmark> landmarks)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(landmarks);
        for (int i = 0; i < landmarks.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(landmarks[i].Label))
            {
                throw new ArgumentException("Landmark labels must not be empty.", nameof(landmarks));
            }

            ValidatePosition(landmarks[i].Position, nameof(landmarks));
            if (landmarks[i].IncomingControlPoint is Vector2 incoming)
            {
                ValidatePosition(incoming, nameof(landmarks));
            }

            if (landmarks[i].OutgoingControlPoint is Vector2 outgoing)
            {
                ValidatePosition(outgoing, nameof(landmarks));
            }
        }

        return DrawOverImage(image, canvas =>
        {
            foreach (VectorInspectionLandmark landmark in landmarks)
            {
                DrawLandmark(canvas, landmark);
            }
        });
    }

    /// <summary>Renders every requested frame and returns the first plus subsequent pixel-changed frames.</summary>
    /// <param name="width">Frame width in pixels.</param>
    /// <param name="height">Frame height in pixels.</param>
    /// <param name="frames">Strictly increasing, zero-based frame numbers.</param>
    /// <param name="drawFrame">Draws a frame using the existing document/player pipeline.</param>
    /// <param name="changedChannelThreshold">A pixel changes when any RGBA channel differs by more than this byte value.</param>
    /// <param name="background">Background cleared before each frame.</param>
    public static IReadOnlyList<VectorChangedFrame> RenderChangedFrames(
        int width,
        int height,
        IReadOnlyList<int> frames,
        Action<IDrawingCanvas, int> drawFrame,
        byte changedChannelThreshold = 0,
        DrawingColor? background = null)
    {
        return RenderChangedFramesCore(width, height, frames, null, drawFrame,
            changedChannelThreshold, background);
    }

    /// <summary>
    /// Renders only the caller-selected dirty frames, returning the first selected frame and subsequent
    /// pixel-changed selected frames. Frames outside <paramref name="dirtyFrames"/> are never rendered.
    /// </summary>
    /// <remarks>
    /// This overload trusts the caller's dirty-frame selection; it does not compare the current document with a
    /// previous document version. Pixel changes are measured between selected renders, in the order of
    /// <paramref name="frames"/>.
    /// </remarks>
    /// <param name="width">Frame width in pixels.</param>
    /// <param name="height">Frame height in pixels.</param>
    /// <param name="frames">Strictly increasing, zero-based candidate frame numbers.</param>
    /// <param name="dirtyFrames">Frame numbers to render, each of which must occur in <paramref name="frames"/>.</param>
    /// <param name="drawFrame">Draws a selected frame using the existing document/player pipeline.</param>
    /// <param name="changedChannelThreshold">A pixel changes when any RGBA channel differs by more than this byte value.</param>
    /// <param name="background">Background cleared before each frame.</param>
    public static IReadOnlyList<VectorChangedFrame> RenderChangedFrames(
        int width,
        int height,
        IReadOnlyList<int> frames,
        IReadOnlySet<int> dirtyFrames,
        Action<IDrawingCanvas, int> drawFrame,
        byte changedChannelThreshold = 0,
        DrawingColor? background = null)
    {
        ArgumentNullException.ThrowIfNull(dirtyFrames);
        return RenderChangedFramesCore(width, height, frames, dirtyFrames, drawFrame,
            changedChannelThreshold, background);
    }

    private static List<VectorChangedFrame> RenderChangedFramesCore(
        int width,
        int height,
        IReadOnlyList<int> frames,
        IReadOnlySet<int>? dirtyFrames,
        Action<IDrawingCanvas, int> drawFrame,
        byte changedChannelThreshold,
        DrawingColor? background)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(drawFrame);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        int pixelCount = checked(width * height);
        _ = checked(pixelCount * 4);
        if (dirtyFrames is null && frames.Count == 0)
        {
            throw new ArgumentException("At least one frame is required.", nameof(frames));
        }

        ValidateFrameNumbers(frames);
        HashSet<int>? requestedFrames = dirtyFrames is null ? null : new HashSet<int>(frames);
        HashSet<int>? selectedFrames = null;
        if (dirtyFrames is not null)
        {
            selectedFrames = new HashSet<int>();
            foreach (int dirtyFrame in dirtyFrames)
            {
                ArgumentOutOfRangeException.ThrowIfNegative(dirtyFrame);
                if (requestedFrames is null || !requestedFrames.Contains(dirtyFrame))
                {
                    throw new ArgumentException(
                        "Every dirty frame must be included in the requested frame sequence.", nameof(dirtyFrames));
                }

                selectedFrames.Add(dirtyFrame);
            }
        }

        List<VectorChangedFrame> changed = [];
        VectorInspectionImage? previous = null;
        for (int index = 0; index < frames.Count; index++)
        {
            int frame = frames[index];
            if (selectedFrames is not null && !selectedFrames.Contains(frame))
            {
                continue;
            }

            VectorInspectionImage image = VectorPreviewRenderer.RenderFrameRgba8(
                width, height, frame, drawFrame, background);
            int changedPixels = previous is null ? pixelCount :
                CountChangedPixels(previous, image, changedChannelThreshold);
            if (previous is null || changedPixels > 0)
            {
                changed.Add(new VectorChangedFrame(frame, image, changedPixels,
                    changedPixels / (float)pixelCount));
            }

            previous = image;
        }

        return changed;
    }

    /// <summary>Measures adjacent rendered-frame silhouette changes, centroid motion, and temporal jitter.</summary>
    public static VectorImageSequenceDiagnostics AnalyzeRenderedSequence(
        IReadOnlyList<int> frames,
        Func<int, VectorInspectionImage> renderFrame,
        byte alphaThreshold = 1)
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(renderFrame);
        ValidateFrameNumbers(frames);
        if (frames.Count == 0)
        {
            throw new ArgumentException("At least one frame is required.", nameof(frames));
        }

        List<VectorInspectionImage> images = new(frames.Count);
        List<VectorSilhouetteMetrics> metrics = new(frames.Count);
        for (int i = 0; i < frames.Count; i++)
        {
            VectorInspectionImage image = renderFrame(frames[i]) ??
                throw new InvalidOperationException($"Rendering frame {frames[i]} returned null.");
            if (i > 0 && (image.Width != images[0].Width || image.Height != images[0].Height))
            {
                throw new ArgumentException("Rendered frames must have identical dimensions.", nameof(renderFrame));
            }

            images.Add(image);
            metrics.Add(MeasureSilhouette(image, alphaThreshold));
        }

        List<VectorImageFrameDelta> deltas = [];
        double totalJitter = 0;
        float maxJitter = 0;
        int jitterSamples = 0;
        for (int i = 1; i < images.Count; i++)
        {
            VectorSilhouetteComparison comparison = CompareSilhouettes(images[i - 1], images[i], alphaThreshold);
            Vector2? previousCenter = metrics[i - 1].Centroid;
            Vector2? currentCenter = metrics[i].Centroid;
            float displacement = previousCenter is Vector2 first && currentCenter is Vector2 second
                ? Vector2.Distance(first, second)
                : 0;
            int changedPixels = CountChangedPixels(images[i - 1], images[i], 0);
            float changedRatio = changedPixels / (float)checked(images[i].Width * images[i].Height);
            float jitter = 0;
            if (i >= 2 && metrics[i - 2].Centroid is Vector2 prior && previousCenter is Vector2 middle &&
                currentCenter is Vector2 current)
            {
                jitter = (current - middle - (middle - prior)).Length();
                totalJitter += jitter;
                maxJitter = Math.Max(maxJitter, jitter);
                jitterSamples++;
            }

            deltas.Add(new VectorImageFrameDelta(frames[i - 1], frames[i],
                comparison.IntersectionOverUnion, displacement, changedRatio, jitter));
        }

        return new VectorImageSequenceDiagnostics(deltas,
            jitterSamples == 0 ? 0 : totalJitter / jitterSamples, maxJitter);
    }

    /// <summary>Compares path contours over time to find point jitter and contour topology discontinuities.</summary>
    /// <param name="paths">Paths sampled on successive frames.</param>
    /// <param name="firstFrame">Frame index associated with <paramref name="paths"/>' first item.</param>
    /// <param name="samplesPerContour">Arc-length samples used to compare corresponding contours.</param>
    /// <param name="flattenTolerance">Maximum curve flattening deviation in path units.</param>
    public static VectorPathSequenceDiagnostics AnalyzePathSequence(
        IReadOnlyList<DrawingPath> paths,
        int firstFrame = 0,
        int samplesPerContour = 32,
        float flattenTolerance = 0.25f)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0)
        {
            throw new ArgumentException("At least one path is required.", nameof(paths));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(firstFrame);
        ArgumentOutOfRangeException.ThrowIfLessThan(samplesPerContour, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(samplesPerContour, 256);
        if (!float.IsFinite(flattenTolerance) || flattenTolerance <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(flattenTolerance));
        }

        List<DrawingContour[]> contours = new(paths.Count);
        for (int i = 0; i < paths.Count; i++)
        {
            ArgumentNullException.ThrowIfNull(paths[i]);
            contours.Add(DrawingPathFlattener.Flatten(paths[i], flattenTolerance));
        }

        List<VectorContourContinuity> pairs = [];
        for (int i = 1; i < paths.Count; i++)
        {
            DrawingContour[] previous = contours[i - 1];
            DrawingContour[] current = contours[i];
            bool countChanged = previous.Length != current.Length;
            bool topologyChanged = !paths[i - 1].Verbs.Span.SequenceEqual(paths[i].Verbs.Span);
            for (int contourIndex = 0; contourIndex < Math.Min(previous.Length, current.Length); contourIndex++)
            {
                topologyChanged |= previous[contourIndex].IsClosed != current[contourIndex].IsClosed;
            }
            (float mean, float maximum) = CompareContours(previous, current, samplesPerContour);
            pairs.Add(new VectorContourContinuity(checked(firstFrame + i - 1), checked(firstFrame + i), countChanged,
                topologyChanged, mean, maximum));
        }

        double totalJitter = 0;
        float maximumJitter = 0;
        int jitterCount = 0;
        for (int i = 2; i < paths.Count; i++)
        {
            if (contours[i - 2].Length != contours[i - 1].Length ||
                contours[i - 1].Length != contours[i].Length ||
                pairs[i - 2].TopologyChanged || pairs[i - 1].TopologyChanged)
            {
                continue;
            }

            double sum = 0;
            int sampleCount = 0;
            for (int contourIndex = 0; contourIndex < contours[i].Length; contourIndex++)
            {
                Vector2[] before = Resample(contours[i - 2][contourIndex], samplesPerContour);
                Vector2[] middle = Resample(contours[i - 1][contourIndex], samplesPerContour);
                Vector2[] after = Resample(contours[i][contourIndex], samplesPerContour);
                for (int point = 0; point < samplesPerContour; point++)
                {
                    sum += (after[point] - middle[point] * 2 + before[point]).Length();
                    sampleCount++;
                }
            }

            float jitter = sampleCount == 0 ? 0 : (float)(sum / sampleCount);
            pairs[i - 1].TemporalJitter = jitter;
            totalJitter += jitter;
            maximumJitter = Math.Max(maximumJitter, jitter);
            jitterCount++;
        }

        return new VectorPathSequenceDiagnostics(pairs,
            jitterCount == 0 ? 0 : totalJitter / jitterCount, maximumJitter);
    }

    private static VectorInspectionImage DrawOverImage(
        VectorInspectionImage image,
        Action<SoftwareDrawingCanvas> drawOverlay)
    {
        using SoftwareDrawingDevice device = new();
        using SoftwareDrawingTarget target = (SoftwareDrawingTarget)device.CreateTarget(
            image.Width, image.Height, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Premultiplied);
        using SoftwareDrawingImage source = new(image.CopyPixels(), image.Width, image.Height,
            image.RowStrideBytes, DrawingPixelFormat.Rgba8Unorm, DrawingAlphaMode.Straight);
        using (SoftwareDrawingCanvas canvas = device.BeginDraw(target))
        {
            canvas.Clear(DrawingColor.Transparent);
            canvas.DrawImage(source, new DrawingRect(0, 0, image.Width, image.Height),
                new DrawingRect(0, 0, image.Width, image.Height));
            drawOverlay(canvas);
        }

        return new VectorInspectionImage(image.Width, image.Height, CopyStraightRgba8(target.Image));
    }

    private static void DrawBezierHandles(SoftwareDrawingCanvas canvas, DrawingPath path)
    {
        ReadOnlySpan<DrawingPathVerb> verbs = path.Verbs.Span;
        ReadOnlySpan<Vector2> points = path.Points.Span;
        DrawingBrush handleBrush = DrawingBrush.Solid(new DrawingColor(1, 0.72f, 0.1f));
        DrawingStrokeStyle style = new(1, dashPattern: [2, 2]);
        int pointIndex = 0;
        Vector2 anchor = default, start = default;
        for (int i = 0; i < verbs.Length; i++)
        {
            switch (verbs[i])
            {
                case DrawingPathVerb.MoveTo:
                    anchor = start = points[pointIndex++];
                    break;
                case DrawingPathVerb.LineTo:
                    anchor = points[pointIndex++];
                    break;
                case DrawingPathVerb.QuadTo:
                    {
                        Vector2 control = points[pointIndex++], end = points[pointIndex++];
                        canvas.DrawLine(anchor, control, handleBrush, style);
                        canvas.DrawLine(control, end, handleBrush, style);
                        anchor = end;
                        break;
                    }
                case DrawingPathVerb.CubicTo:
                    {
                        Vector2 firstControl = points[pointIndex++], secondControl = points[pointIndex++], end = points[pointIndex++];
                        canvas.DrawLine(anchor, firstControl, handleBrush, style);
                        canvas.DrawLine(secondControl, end, handleBrush, style);
                        anchor = end;
                        break;
                    }
                case DrawingPathVerb.Close:
                    anchor = start;
                    break;
            }
        }
    }

    private static void DrawPoint(SoftwareDrawingCanvas canvas, VectorPathPoint point)
    {
        if (point.Kind == VectorPathPointKind.Control)
        {
            canvas.FillRect(new DrawingRect(point.Position.X - 2, point.Position.Y - 2, 4, 4),
                DrawingBrush.Solid(new DrawingColor(1, 0.72f, 0.1f)));
        }
        else
        {
            canvas.FillEllipse(new DrawingEllipse(point.Position, 2, 2),
                DrawingBrush.Solid(new DrawingColor(0.1f, 1, 0.65f)));
        }
    }

    private static void DrawLandmark(SoftwareDrawingCanvas canvas, VectorInspectionLandmark landmark)
    {
        DrawingBrush controlBrush = DrawingBrush.Solid(new DrawingColor(1, 0.72f, 0.1f));
        DrawingStrokeStyle handleStyle = new(1, dashPattern: [2, 2]);
        if (landmark.IncomingControlPoint is Vector2 incoming)
        {
            canvas.DrawLine(incoming, landmark.Position, controlBrush, handleStyle);
            DrawControl(canvas, incoming);
        }

        if (landmark.OutgoingControlPoint is Vector2 outgoing)
        {
            canvas.DrawLine(landmark.Position, outgoing, controlBrush, handleStyle);
            DrawControl(canvas, outgoing);
        }

        canvas.DrawLine(landmark.Position + new Vector2(-4, 0), landmark.Position + new Vector2(4, 0),
            DrawingBrush.Solid(new DrawingColor(0.1f, 1, 0.65f)), new DrawingStrokeStyle(1));
        canvas.DrawLine(landmark.Position + new Vector2(0, -4), landmark.Position + new Vector2(0, 4),
            DrawingBrush.Solid(new DrawingColor(0.1f, 1, 0.65f)), new DrawingStrokeStyle(1));
        canvas.FillEllipse(new DrawingEllipse(landmark.Position, 2, 2),
            DrawingBrush.Solid(new DrawingColor(0.1f, 1, 0.65f)));
        DrawLabel(canvas, landmark.Position, landmark.Label, DrawingColor.White);
    }

    private static void DrawControl(SoftwareDrawingCanvas canvas, Vector2 position) =>
        canvas.FillRect(new DrawingRect(position.X - 2, position.Y - 2, 4, 4),
            DrawingBrush.Solid(new DrawingColor(1, 0.72f, 0.1f)));

    private static void DrawLabel(SoftwareDrawingCanvas canvas, Vector2 position, string label, DrawingColor color)
    {
        DrawingTextStyle style = new(LabelFont, 7, color);
        DrawingGlyphRun run = TextShaper.Shape(label.AsSpan(), in style);
        canvas.DrawGlyphRun(run, position + new Vector2(3, -2), DrawingBrush.Solid(color));
    }

    private static (float Mean, float Maximum) CompareContours(
        DrawingContour[] first,
        DrawingContour[] second,
        int sampleCount)
    {
        double total = 0;
        int count = 0;
        float maximum = 0;
        for (int i = 0; i < Math.Min(first.Length, second.Length); i++)
        {
            Vector2[] a = Resample(first[i], sampleCount);
            Vector2[] b = Resample(second[i], sampleCount);
            for (int point = 0; point < sampleCount; point++)
            {
                float distance = Vector2.Distance(a[point], b[point]);
                total += distance;
                maximum = Math.Max(maximum, distance);
                count++;
            }
        }

        return (count == 0 ? 0 : (float)(total / count), maximum);
    }

    private static Vector2[] Resample(DrawingContour contour, int sampleCount)
    {
        ReadOnlySpan<Vector2> points = contour.Span;
        Vector2[] result = new Vector2[sampleCount];
        if (points.Length == 0)
        {
            return result;
        }

        if (points.Length == 1)
        {
            Array.Fill(result, points[0]);
            return result;
        }

        float[] cumulative = new float[points.Length];
        for (int i = 1; i < points.Length; i++)
        {
            cumulative[i] = cumulative[i - 1] + Vector2.Distance(points[i - 1], points[i]);
        }

        float totalLength = cumulative[^1];
        for (int sample = 0; sample < sampleCount; sample++)
        {
            float fraction = contour.IsClosed ? sample / (float)sampleCount :
                sampleCount == 1 ? 0 : sample / (float)(sampleCount - 1);
            float distance = totalLength * fraction;
            int segment = 1;
            while (segment < cumulative.Length - 1 && cumulative[segment] < distance)
            {
                segment++;
            }

            float segmentLength = cumulative[segment] - cumulative[segment - 1];
            float amount = segmentLength <= 0 ? 0 : (distance - cumulative[segment - 1]) / segmentLength;
            result[sample] = Vector2.Lerp(points[segment - 1], points[segment], amount);
        }

        return result;
    }

    private static int CountChangedPixels(
        VectorInspectionImage first,
        VectorInspectionImage second,
        byte threshold)
    {
        ValidateMatchingImages(first, second);
        ReadOnlySpan<byte> a = first.Pixels.Span;
        ReadOnlySpan<byte> b = second.Pixels.Span;
        int changed = 0;
        for (int i = 0; i < a.Length; i += 4)
        {
            if (Math.Abs(a[i] - b[i]) > threshold ||
                Math.Abs(a[i + 1] - b[i + 1]) > threshold ||
                Math.Abs(a[i + 2] - b[i + 2]) > threshold ||
                Math.Abs(a[i + 3] - b[i + 3]) > threshold)
            {
                changed++;
            }
        }

        return changed;
    }

    private static void ValidateFrameNumbers(IReadOnlyList<int> frames)
    {
        int previous = -1;
        for (int i = 0; i < frames.Count; i++)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(frames[i]);
            if (frames[i] <= previous)
            {
                throw new ArgumentException("Frame numbers must be strictly increasing.", nameof(frames));
            }

            previous = frames[i];
        }
    }

    private static void ValidateMatchingImages(VectorInspectionImage first, VectorInspectionImage second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        if (first.Width != second.Width || first.Height != second.Height)
        {
            throw new ArgumentException("Images must have identical dimensions.");
        }
    }

    private static byte[] CopyStraightRgba8(SoftwareDrawingImage image)
    {
        byte[] pixels = image.Buffer.ToArray();
        for (int i = 0; i < pixels.Length; i += 4)
        {
            byte alpha = pixels[i + 3];
            if (alpha == 0)
            {
                pixels[i] = pixels[i + 1] = pixels[i + 2] = 0;
                continue;
            }

            pixels[i] = ToByte(pixels[i] / (float)alpha);
            pixels[i + 1] = ToByte(pixels[i + 1] / (float)alpha);
            pixels[i + 2] = ToByte(pixels[i + 2] / (float)alpha);
        }

        return pixels;
    }

    private static byte ToByte(float value) =>
        (byte)Math.Clamp((int)MathF.Round(Math.Clamp(value, 0, 1) * 255), 0, 255);

    private static int Luminance(byte red, byte green, byte blue) =>
        (red * 54 + green * 183 + blue * 19 + 128) >> 8;

    private static int InkCoverage(byte red, byte green, byte blue, byte alpha)
    {
        int luminance = Luminance(red, green, blue);
        return (alpha * (byte.MaxValue - luminance) + byte.MaxValue / 2) / byte.MaxValue;
    }

    private static (byte Red, byte Green, byte Blue) HeatColor(int value)
    {
        float amount = value / 255f;
        float red, green, blue;
        if (amount < 0.25f)
        {
            red = 0;
            green = 0;
            blue = amount * 4;
        }
        else if (amount < 0.5f)
        {
            red = 0;
            green = (amount - 0.25f) * 4;
            blue = 1;
        }
        else if (amount < 0.75f)
        {
            red = (amount - 0.5f) * 4;
            green = 1;
            blue = 1 - red;
        }
        else
        {
            red = 1;
            green = 1 - (amount - 0.75f) * 4;
            blue = 0;
        }

        return (ToByte(red), ToByte(green), ToByte(blue));
    }

    private static bool IsFinite(Vector2 position) =>
        float.IsFinite(position.X) && float.IsFinite(position.Y);

    private static void ValidatePosition(Vector2 position, string parameterName)
    {
        if (!IsFinite(position))
        {
            throw new ArgumentException("Positions must be finite.", parameterName);
        }
    }

    private static void ValidateMatrix(Matrix3x2 matrix)
    {
        if (!float.IsFinite(matrix.M11) || !float.IsFinite(matrix.M12) ||
            !float.IsFinite(matrix.M21) || !float.IsFinite(matrix.M22) ||
            !float.IsFinite(matrix.M31) || !float.IsFinite(matrix.M32))
        {
            throw new ArgumentException("The transform must contain only finite values.", nameof(matrix));
        }
    }
}
