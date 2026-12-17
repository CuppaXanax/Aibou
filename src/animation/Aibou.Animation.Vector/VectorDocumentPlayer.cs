using System.Numerics;
using System.Text;
using Aibou.Animation.Curves;
using Aibou.Drawing;

namespace Aibou.Animation.Vector;

/// <summary>Immutable, prepared runtime for rendering shots from a vector document.</summary>
public sealed class VectorDocumentPlayer
{
    private const int MaximumPreparedTweenFrames = 16_384;
    private const int MaximumPreparedTweenPoints = 1_000_000;
    private const int MaximumPreparedFrameSymbols = 16_384;
    private readonly VectorMovie _movie;
    private readonly Dictionary<string, PreparedShot> _shots;
    private readonly Dictionary<string, PreparedArtwork> _artworks;
    private readonly int _width;
    private readonly int _height;
    private readonly int _framesPerSecond;

    /// <summary>Prepares a defensive snapshot of a document for allocation-free warmed playback.</summary>
    /// <param name="document">The editable document to snapshot.</param>
    /// <param name="resolveImage">Resolves borrowed image resources referenced by raster cels.</param>
    public VectorDocumentPlayer(VectorDocument document, Func<string, IDrawingImage>? resolveImage = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        VectorDocumentEditor.Validate(document);
        _width = document.Width;
        _height = document.Height;
        _framesPerSecond = document.Fps;

        Dictionary<string, PreparedArtwork> artworks = new(StringComparer.Ordinal);

        Dictionary<string, IDrawingImage> images = new(StringComparer.Ordinal);
        long preparedTweenFrames = 0;
        long preparedTweenPoints = 0;
        foreach (VectorArtwork source in document.Symbols)
        {
            PreparedLayer[] layers = new PreparedLayer[source.Layers.Count];
            for (int i = 0; i < layers.Length; i++)
            {
                VectorLayer layer = source.Layers[i];
                layers[i] = PrepareLayer(layer, document.Fps, resolveImage, images,
                    ref preparedTweenFrames, ref preparedTweenPoints);
            }

            artworks.Add(source.Id, new PreparedArtwork(source.Id, layers));
        }

        _shots = new Dictionary<string, PreparedShot>(StringComparer.Ordinal);
        foreach (VectorShot shot in document.Shots)
        {
            _shots.Add(shot.Id, new PreparedShot(artworks[shot.Symbol], shot.Frames));
        }

        if (preparedTweenFrames > MaximumPreparedTweenFrames)
        {
            throw new ArgumentOutOfRangeException(nameof(document),
                $"Document needs {preparedTweenFrames} prepared tween frames, exceeding the limit of {MaximumPreparedTweenFrames}.");
        }

        if (preparedTweenPoints > MaximumPreparedTweenPoints)
        {
            throw new ArgumentOutOfRangeException(nameof(document),
                $"Document needs {preparedTweenPoints} prepared tween points, exceeding the limit of {MaximumPreparedTweenPoints}.");
        }

        _artworks = artworks;
        _movie = PrepareMovie(document, artworks, _shots);
    }

    /// <summary>Draws a zero-based frame from a shot. The canvas and resolved images remain caller-owned.</summary>
    public void Draw(IDrawingCanvas canvas, string shotId, int frame)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentException.ThrowIfNullOrWhiteSpace(shotId);
        ArgumentOutOfRangeException.ThrowIfNegative(frame);

        if (!_shots.TryGetValue(shotId, out PreparedShot? shot))
        {
            throw new KeyNotFoundException($"Unknown vector shot '{shotId}'.");
        }

        if (frame >= shot.Frames)
        {
            throw new ArgumentOutOfRangeException(nameof(frame), $"Frame must be in the shot range [0, {shot.Frames}).");
        }

        _movie.Draw(shot.FrameSymbols[frame], canvas, 0);
    }

    /// <summary>Gets stable slash-separated layer addresses reachable from a shot.</summary>
    /// <remarks>
    /// Addresses start with the root artwork ID and layer ID. Nested artwork adds its symbol ID
    /// and layer ID, for example <c>scene/actor/face/ink</c>. A backslash escapes a slash or
    /// backslash within an ID component.
    /// </remarks>
    public IReadOnlyList<string> GetLayerAddresses(string shotId)
    {
        PreparedShot shot = GetShot(shotId);
        List<string> addresses = [];
        CollectLayerAddresses(_artworks, _artworks[shot.RootId], [], addresses, 0);
        return addresses;
    }

    /// <summary>Draws only the addressed layer, or its entire nested artwork subtree.</summary>
    /// <param name="canvas">Caller-owned drawing canvas.</param>
    /// <param name="shotId">Shot containing the layer.</param>
    /// <param name="frame">Zero-based frame in the shot.</param>
    /// <param name="layerAddress">An address returned by <see cref="GetLayerAddresses"/>.</param>
    public void DrawLayer(IDrawingCanvas canvas, string shotId, int frame, string layerAddress)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentException.ThrowIfNullOrWhiteSpace(layerAddress);
        PreparedShot shot = GetFrame(shotId, frame);
        string[] addressComponents = ParseLayerAddress(layerAddress);
        if (!GetLayerAddresses(shotId).Contains(layerAddress, StringComparer.Ordinal))
        {
            throw new KeyNotFoundException($"Unknown layer address '{layerAddress}' in shot '{shotId}'.");
        }

        const string isolatedSymbolName = "__vector_document_isolated_layer";
        VectorSymbol symbol = new(isolatedSymbolName, _width, _height, _framesPerSecond);
        AddArtworkElements(_artworks, _artworks[shot.RootId], frame, symbol,
            Matrix3x2.Identity, 1, 0, addressComponents, 0);
        new VectorMovie([symbol], maxPreparedMorphSamples: 0, maxPreparedGlyphRuns: 0)
            .Draw(isolatedSymbolName, canvas, 0);
    }

    private PreparedShot GetShot(string shotId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shotId);
        if (!_shots.TryGetValue(shotId, out PreparedShot? shot))
        {
            throw new KeyNotFoundException($"Unknown vector shot '{shotId}'.");
        }

        return shot;
    }

    private PreparedShot GetFrame(string shotId, int frame)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        PreparedShot shot = GetShot(shotId);
        if (frame >= shot.Frames)
        {
            throw new ArgumentOutOfRangeException(nameof(frame), $"Frame must be in the shot range [0, {shot.Frames}).");
        }

        return shot;
    }

    private static void CollectLayerAddresses(Dictionary<string, PreparedArtwork> artworks,
        PreparedArtwork artwork, List<string> addressComponents, List<string> addresses, int depth)
    {
        if (depth > 64)
        {
            throw new InvalidOperationException("Vector artwork nesting exceeded the validated depth.");
        }

        foreach (PreparedLayer layer in artwork.Layers)
        {
            addressComponents.Add(artwork.Id);
            addressComponents.Add(layer.Id);
            addresses.Add(FormatLayerAddress(addressComponents));
            foreach (string childId in layer.Cels
                         .Select(cel => cel.Visual.ChildId)
                         .OfType<string>()
                         .Distinct(StringComparer.Ordinal))
            {
                CollectLayerAddresses(artworks, artworks[childId], addressComponents, addresses, depth + 1);
            }

            addressComponents.RemoveAt(addressComponents.Count - 1);
            addressComponents.RemoveAt(addressComponents.Count - 1);
        }
    }

    private static string FormatLayerAddress(List<string> addressComponents)
    {
        StringBuilder address = new();
        for (int i = 0; i < addressComponents.Count; i++)
        {
            if (i > 0) { address.Append('/'); }
            foreach (char character in addressComponents[i])
            {
                if (character is '/' or '\\') { address.Append('\\'); }
                address.Append(character);
            }
        }

        return address.ToString();
    }

    private static string[] ParseLayerAddress(string layerAddress)
    {
        List<string> components = [];
        StringBuilder component = new();
        for (int i = 0; i < layerAddress.Length; i++)
        {
            char character = layerAddress[i];
            if (character == '\\')
            {
                if (++i >= layerAddress.Length || layerAddress[i] is not ('/' or '\\'))
                {
                    throw new ArgumentException("Layer address escapes must quote a slash or backslash.",
                        nameof(layerAddress));
                }

                component.Append(layerAddress[i]);
            }
            else if (character == '/')
            {
                if (component.Length == 0)
                {
                    throw new ArgumentException("Layer address components must not be empty.", nameof(layerAddress));
                }

                components.Add(component.ToString());
                component.Clear();
            }
            else
            {
                component.Append(character);
            }
        }

        if (component.Length == 0)
        {
            throw new ArgumentException("Layer address components must not be empty.", nameof(layerAddress));
        }

        components.Add(component.ToString());
        if (components.Count < 2 || (components.Count & 1) != 0)
        {
            throw new ArgumentException("Layer addresses must contain artwork/layer component pairs.",
                nameof(layerAddress));
        }

        return components.ToArray();
    }

    private static VectorMovie PrepareMovie(VectorDocument document, Dictionary<string, PreparedArtwork> artworks,
        Dictionary<string, PreparedShot> shots)
    {
        Dictionary<string, int> maximumFramesByRoot = new(StringComparer.Ordinal);
        foreach (PreparedShot shot in shots.Values)
        {
            string rootId = shot.Root!.Id;
            if (!maximumFramesByRoot.TryGetValue(rootId, out int current) || shot.Frames > current)
            {
                maximumFramesByRoot[rootId] = shot.Frames;
            }
        }

        long frameSymbolCount = 0;
        foreach (int frames in maximumFramesByRoot.Values)
        {
            frameSymbolCount += frames;
        }

        if (frameSymbolCount > MaximumPreparedFrameSymbols)
        {
            throw new ArgumentOutOfRangeException(nameof(document),
                $"Document needs {frameSymbolCount} prepared frame symbols, exceeding the limit of {MaximumPreparedFrameSymbols}.");
        }

        List<VectorSymbol> symbols = new((int)frameSymbolCount);
        Dictionary<FrameVariantKey, string> frameNames = new();
        int rootIndex = 0;
        foreach (KeyValuePair<string, int> root in maximumFramesByRoot)
        {
            PreparedArtwork artwork = artworks[root.Key];
            for (int frame = 0; frame < root.Value; frame++)
            {
                string name = $"__vector_document_{rootIndex}_{frame}";
                VectorSymbol symbol = new(name, document.Width, document.Height, document.Fps);
                AddArtworkElements(artworks, artwork, frame, symbol, Matrix3x2.Identity, 1, 0, null, 0);
                symbols.Add(symbol);
                frameNames.Add(new FrameVariantKey(root.Key, frame), name);
            }

            rootIndex++;
        }

        foreach (PreparedShot shot in shots.Values)
        {
            string rootId = shot.Root!.Id;
            string[] frameSymbols = new string[shot.Frames];
            for (int frame = 0; frame < frameSymbols.Length; frame++)
            {
                frameSymbols[frame] = frameNames[new FrameVariantKey(rootId, frame)];
            }

            shot.FrameSymbols = frameSymbols;
            shot.Root = null;
        }

        return new VectorMovie(symbols, maxPreparedMorphSamples: 0, maxPreparedGlyphRuns: 0);
    }

    private static void AddArtworkElements(Dictionary<string, PreparedArtwork> artworks, PreparedArtwork artwork,
        int frame, VectorSymbol output, Matrix3x2 parentMatrix, float parentOpacity, int depth,
        string[]? layerAddress, int addressComponentIndex)
    {
        if (depth > 64)
        {
            throw new InvalidOperationException("Vector artwork nesting exceeded the validated depth.");
        }

        for (int i = 0; i < artwork.Layers.Length; i++)
        {
            PreparedLayer layer = artwork.Layers[i];
            bool matchesAddress = layerAddress is not null &&
                addressComponentIndex + 1 < layerAddress.Length &&
                string.Equals(layerAddress[addressComponentIndex], artwork.Id, StringComparison.Ordinal) &&
                string.Equals(layerAddress[addressComponentIndex + 1], layer.Id, StringComparison.Ordinal);
            bool selected = layerAddress is null ||
                matchesAddress && layerAddress.Length == addressComponentIndex + 2;
            bool containsTarget = layerAddress is null ||
                matchesAddress && layerAddress.Length >= addressComponentIndex + 2;
            if (!selected && !containsTarget)
            {
                continue;
            }

            int celIndex = FindCel(layer.Cels, frame);
            if (celIndex < 0)
            {
                continue;
            }

            PreparedCel cel = layer.Cels[celIndex];
            PreparedVisual visual = cel.Visual;
            if (celIndex + 1 < layer.Cels.Length && cel.TweenVisuals is not null &&
                frame < layer.Cels[celIndex + 1].Frame)
            {
                int steppedFrame = cel.Frame + ((frame - cel.Frame) / layer.Step) * layer.Step;
                visual = cel.TweenVisuals[steppedFrame - cel.Frame];
            }

            PoseSample pose = SamplePose(layer, frame);
            if (pose.Hidden)
            {
                continue;
            }

            Matrix3x2 localMatrix = CreatePoseMatrix(pose);
            Matrix3x2 combinedMatrix = localMatrix * parentMatrix;
            float opacity = parentOpacity * pose.Transform.Opacity;
            if (visual.ChildId is string childId)
            {
                bool targetIsNestedInChild = layerAddress is not null && !selected &&
                    addressComponentIndex + 2 < layerAddress.Length &&
                    string.Equals(layerAddress[addressComponentIndex + 2], childId, StringComparison.Ordinal);
                if (selected || layerAddress is null)
                {
                    AddArtworkElements(artworks, artworks[childId], frame, output, combinedMatrix, opacity, depth + 1,
                        null, 0);
                }
                else if (targetIsNestedInChild)
                {
                    AddArtworkElements(artworks, artworks[childId], frame, output, combinedMatrix, opacity, depth + 1,
                        layerAddress, addressComponentIndex + 2);
                }

                continue;
            }

            if (!selected)
            {
                continue;
            }

            DrawingPath? path = visual.Path ?? visual.ImagePath;
            if (path is null)
            {
                continue;
            }

            output.Add(new VectorPathElement(path, visual.FillBrush,
                new VectorTransform2D(Vector2.Zero, 0, Vector2.One, opacity))
            {
                Stroke = visual.Image is null ? visual.StrokeBrush : null,
                StrokeStyle = visual.StrokeStyle ?? new DrawingStrokeStyle(),
                PreparedMatrix = combinedMatrix
            });
        }
    }

    private static Matrix3x2 CreatePoseMatrix(PoseSample pose) =>
        Matrix3x2.CreateTranslation(-pose.Pivot) *
        Matrix3x2.CreateScale(pose.Transform.Scale) *
        Matrix3x2.CreateRotation(pose.Transform.Rotation) *
        Matrix3x2.CreateTranslation(pose.Transform.Position + pose.Pivot);

    private static PreparedLayer PrepareLayer(VectorLayer layer, int framesPerSecond, Func<string, IDrawingImage>? resolveImage,
        Dictionary<string, IDrawingImage> images, ref long preparedTweenFrames, ref long preparedTweenPoints)
    {
        List<VectorCel> sourceCels = layer.Cels;
        PreparedCel[] cels = new PreparedCel[sourceCels.Count];
        for (int i = 0; i < cels.Length; i++)
        {
            VectorCel cel = sourceCels[i];
            float[]? ease = CopyFour(cel.Ease, "cel ease");
            cels[i] = new PreparedCel(cel.Frame, ease, cel.Tween, PrepareVisual(cel, resolveImage, images),
                cel.Correspondence is null ? null : (int[])cel.Correspondence.Clone(), cel.Normalize);
        }

        for (int i = 0; i + 1 < cels.Length; i++)
        {
            PreparedCel from = cels[i];
            PreparedCel to = cels[i + 1];
            if (!from.Tween)
            {
                continue;
            }

            int count = to.Frame - from.Frame;
            preparedTweenFrames += count;
            if (preparedTweenFrames > MaximumPreparedTweenFrames)
            {
                throw new ArgumentOutOfRangeException(nameof(layer), "Prepared tween frames exceed the configured safety limit.");
            }

            if (from.Normalize > MaximumPreparedTweenFrames)
            {
                throw new ArgumentOutOfRangeException(nameof(layer), "Path normalization exceeds the configured sample limit.");
            }

            DrawingPath fromPath = from.Visual.Path!;
            long pointCount = from.Normalize > 0
                ? (long)from.Normalize * CountContours(fromPath)
                : fromPath.Points.Length;
            preparedTweenPoints += (count + 1L) * pointCount;
            if (preparedTweenPoints > MaximumPreparedTweenPoints)
            {
                throw new ArgumentOutOfRangeException(nameof(layer), "Prepared tween geometry exceeds the configured safety limit.");
            }

            from.TweenVisuals = PrepareTween(from, to, count + 1);
        }

        PreparedPose[] poses = PreparePoses(layer);
        PreparedTimeline timeline = PrepareTimeline(poses, framesPerSecond);
        return new PreparedLayer(layer.Id, layer.Step, cels, poses, timeline, framesPerSecond);
    }

    private static PreparedVisual PrepareVisual(VectorCel cel, Func<string, IDrawingImage>? resolveImage,
        Dictionary<string, IDrawingImage> images)
    {
        DrawingPath? path = cel.Path is null ? null : VectorSvgImporter.ParsePath(cel.Path);
        string? childId = string.IsNullOrWhiteSpace(cel.Symbol) ? null : cel.Symbol;
        IDrawingImage? image = null;
        if (!string.IsNullOrWhiteSpace(cel.Image))
        {
            if (!images.TryGetValue(cel.Image, out image))
            {
                image = resolveImage?.Invoke(cel.Image) ??
                    throw new ArgumentException($"No image resolver supplied a resource for '{cel.Image}'.");
                images.Add(cel.Image, image);
            }
        }

        DrawingColor fill = ParseColor(cel.Fill, allowNone: true);
        DrawingColor? gradientEnd = cel.GradientEnd is null ? null : ParseColor(cel.GradientEnd, allowNone: false);
        DrawingColor stroke = ParseColor(cel.Stroke, allowNone: true);
        DrawingBrush fillBrush = image is null
            ? CreateFill(fill, gradientEnd, cel.Gradient)
            : DrawingBrush.Image(image, Matrix3x2.Identity);
        DrawingPath? imagePath = image is null ? null :
            DrawingPath.CreateRect(new DrawingRect(0, 0, image.Width, image.Height));
        DrawingBrush? strokeBrush = cel.Stroke.Equals("none", StringComparison.OrdinalIgnoreCase)
            ? null
            : DrawingBrush.Solid(stroke);
        DrawingStrokeStyle? strokeStyle = strokeBrush is null ? null : new DrawingStrokeStyle(cel.StrokeWidth);
        Vector2 start = cel.Gradient is { Length: 4 } gradient
            ? new Vector2(gradient[0], gradient[1]) : default;
        Vector2 end = cel.Gradient is { Length: 4 } points
            ? new Vector2(points[2], points[3]) : default;
        return new PreparedVisual(path, imagePath, childId, image, fillBrush, strokeBrush, strokeStyle,
            fill, stroke, gradientEnd is not null && cel.Gradient is not null, start, end,
            gradientEnd ?? fill, cel.StrokeWidth);
    }

    private static PreparedVisual[] PrepareTween(PreparedCel from, PreparedCel to, int frameCount)
    {
        DrawingPath[] paths = PrepareCorrespondingPaths(from.Visual.Path!, to.Visual.Path!, from.Correspondence,
            from.Normalize, frameCount, from.Ease);
        PreparedVisual[] visuals = new PreparedVisual[frameCount];
        for (int i = 0; i < frameCount; i++)
        {
            float amount = ApplyEase(i / (float)(frameCount - 1), from.Ease);
            DrawingColor fill = Lerp(from.Visual.FillColor, to.Visual.FillColor, amount);
            DrawingColor stroke = Lerp(from.Visual.StrokeColor, to.Visual.StrokeColor, amount);
            Vector2 gradientStart = Vector2.Lerp(from.Visual.GradientStart, to.Visual.GradientStart, amount);
            Vector2 gradientEnd = Vector2.Lerp(from.Visual.GradientEnd, to.Visual.GradientEnd, amount);
            DrawingBrush fillBrush = from.Visual.IsGradient || to.Visual.IsGradient
                ? DrawingBrush.LinearGradient(gradientStart, gradientEnd,
                    [new DrawingGradientStop(0, fill), new DrawingGradientStop(1,
                        Lerp(from.Visual.GradientEndColor, to.Visual.GradientEndColor, amount))])
                : DrawingBrush.Solid(fill);
            bool hasStroke = from.Visual.StrokeBrush is not null || to.Visual.StrokeBrush is not null;
            DrawingBrush? strokeBrush = hasStroke ? DrawingBrush.Solid(stroke) : null;
            float width = float.Lerp(from.Visual.StrokeWidth, to.Visual.StrokeWidth, amount);
            DrawingStrokeStyle? strokeStyle = hasStroke ? new DrawingStrokeStyle(width) : null;
            visuals[i] = new PreparedVisual(paths[i], null, null, null, fillBrush, strokeBrush, strokeStyle,
                fill, stroke, from.Visual.IsGradient || to.Visual.IsGradient, gradientStart, gradientEnd,
                Lerp(from.Visual.GradientEndColor, to.Visual.GradientEndColor, amount), width);
        }

        return visuals;
    }

    private static DrawingPath[] PrepareCorrespondingPaths(DrawingPath from, DrawingPath to, int[]? correspondence,
        int normalize, int frameCount, float[]? ease)
    {
        if (normalize > 0)
        {
            if (correspondence is not null || normalize < 2)
            {
                throw new ArgumentException("Path normalization requires at least two samples and cannot be combined with correspondence.");
            }

            if (from.FillRule != to.FillRule)
            {
                throw new ArgumentException("Normalized shape tweens need matching fill rules.");
            }

            List<DrawingPath> fromContours = NormalizeContours(from, normalize);
            List<DrawingPath> toContours = NormalizeContours(to, normalize);
            if (fromContours.Count != toContours.Count)
            {
                throw new ArgumentException("Normalized shape tweens need the same number of contours.");
            }

            DrawingPath normalizedFrom = JoinContours(fromContours, from.FillRule);
            DrawingPath normalizedTo = JoinContours(toContours, to.FillRule);
            return InterpolatePaths(normalizedFrom, normalizedTo, null, frameCount, ease);
        }

        if (from.FillRule != to.FillRule ||
            correspondence is null &&
            (!from.Verbs.Span.SequenceEqual(to.Verbs.Span) ||
             from.Points.Length != to.Points.Length))
        {
            throw new ArgumentException("Tween paths need matching topology, correspondence, or normalization.");
        }

        if (correspondence is not null &&
            (correspondence.Length != from.Points.Length ||
             correspondence.Any(index => index < 0 || index >= to.Points.Length)))
        {
            throw new ArgumentException("Path correspondence must map every source point to a destination point.");
        }

        return InterpolatePaths(from, to, correspondence, frameCount, ease);
    }

    private static DrawingPath[] InterpolatePaths(DrawingPath from, DrawingPath to, int[]? correspondence, int frameCount,
        float[]? ease)
    {
        DrawingPath[] samples = new DrawingPath[frameCount];
        ReadOnlySpan<DrawingPathVerb> verbs = from.Verbs.Span;
        Vector2[] fromPoints = from.Points.ToArray();
        Vector2[] toPoints = to.Points.ToArray();
        for (int frame = 0; frame < frameCount; frame++)
        {
            float amount = ApplyEase(frame / (float)(frameCount - 1), ease);
            DrawingPathBuilder builder = new() { FillRule = from.FillRule };
            int point = 0;
            for (int i = 0; i < verbs.Length; i++)
            {
                switch (verbs[i])
                {
                    case DrawingPathVerb.MoveTo:
                        builder.MoveTo(InterpolatePoint(point++, amount));
                        break;
                    case DrawingPathVerb.LineTo:
                        builder.LineTo(InterpolatePoint(point++, amount));
                        break;
                    case DrawingPathVerb.QuadTo:
                        builder.QuadTo(InterpolatePoint(point++, amount), InterpolatePoint(point++, amount));
                        break;
                    case DrawingPathVerb.CubicTo:
                        builder.CubicTo(InterpolatePoint(point++, amount), InterpolatePoint(point++, amount),
                            InterpolatePoint(point++, amount));
                        break;
                    case DrawingPathVerb.Close:
                        builder.Close();
                        break;
                    default:
                        throw new ArgumentException("Unsupported path verb.", nameof(from));
                }
            }

            samples[frame] = builder.Build();

            Vector2 InterpolatePoint(int index, float t)
            {
                Vector2 end = toPoints[correspondence is null ? index : correspondence[index]];
                return Vector2.Lerp(fromPoints[index], end, t);
            }
        }

        return samples;
    }

    private static List<DrawingPath> NormalizeContours(DrawingPath path, int samples)
    {
        List<DrawingPath> contours = [];
        DrawingPathBuilder? contour = null;
        ReadOnlySpan<Vector2> points = path.Points.Span;
        int point = 0;
        ReadOnlySpan<DrawingPathVerb> verbs = path.Verbs.Span;
        for (int i = 0; i < verbs.Length; i++)
        {
            switch (verbs[i])
            {
                case DrawingPathVerb.MoveTo:
                    if (contour is not null)
                    {
                        contours.Add(NormalizeContour(contour.Build(), samples));
                    }

                    contour = new DrawingPathBuilder { FillRule = path.FillRule };
                    contour.MoveTo(points[point++]);
                    break;
                case DrawingPathVerb.LineTo:
                    contour!.LineTo(points[point++]);
                    break;
                case DrawingPathVerb.QuadTo:
                    contour!.QuadTo(points[point++], points[point++]);
                    break;
                case DrawingPathVerb.CubicTo:
                    contour!.CubicTo(points[point++], points[point++], points[point++]);
                    break;
                case DrawingPathVerb.Close:
                    contour!.Close();
                    break;
            }
        }

        if (contour is not null)
        {
            contours.Add(NormalizeContour(contour.Build(), samples));
        }

        if (contours.Count == 0)
        {
            throw new ArgumentException("Normalized shape tweens require paths with at least one contour.");
        }

        return contours;

        static DrawingPath NormalizeContour(DrawingPath contourPath, int pointCount)
        {
            DrawingPathMeasurer measurer = new(contourPath);
            if (measurer.TotalLength <= 0)
            {
                throw new ArgumentException("Normalized shape tweens require contours with non-zero length.");
            }

            bool closed = contourPath.Verbs.Span[^1] == DrawingPathVerb.Close;
            DrawingPathBuilder builder = new() { FillRule = contourPath.FillRule };
            for (int i = 0; i < pointCount; i++)
            {
                float fraction = closed ? i / (float)pointCount : i / (float)(pointCount - 1);
                measurer.SampleAtNormalized(fraction, out Vector2 position, out _);
                if (i == 0)
                {
                    builder.MoveTo(position);
                }
                else
                {
                    builder.LineTo(position);
                }
            }

            if (closed)
            {
                builder.Close();
            }

            return builder.Build();
        }
    }

    private static int CountContours(DrawingPath path)
    {
        int count = 0;
        foreach (DrawingPathVerb verb in path.Verbs.Span)
        {
            if (verb == DrawingPathVerb.MoveTo)
            {
                count++;
            }
        }

        return count;
    }

    private static DrawingPath JoinContours(List<DrawingPath> contours, DrawingFillRule fillRule)
    {
        DrawingPathBuilder builder = new() { FillRule = fillRule };
        for (int i = 0; i < contours.Count; i++)
        {
            DrawingPath contour = contours[i];
            ReadOnlySpan<DrawingPathVerb> verbs = contour.Verbs.Span;
            ReadOnlySpan<Vector2> points = contour.Points.Span;
            int point = 0;
            foreach (DrawingPathVerb verb in verbs)
            {
                switch (verb)
                {
                    case DrawingPathVerb.MoveTo:
                        builder.MoveTo(points[point++]);
                        break;
                    case DrawingPathVerb.LineTo:
                        builder.LineTo(points[point++]);
                        break;
                    case DrawingPathVerb.Close:
                        builder.Close();
                        break;
                }
            }
        }

        return builder.Build();
    }

    private static DrawingBrush CreateFill(DrawingColor fill, DrawingColor? gradientEnd, float[]? endpoints)
    {
        if (gradientEnd is null || endpoints is null)
        {
            return DrawingBrush.Solid(fill);
        }

        return DrawingBrush.LinearGradient(new(endpoints[0], endpoints[1]), new(endpoints[2], endpoints[3]),
            [new DrawingGradientStop(0, fill), new DrawingGradientStop(1, gradientEnd.Value)]);
    }

    private static DrawingColor ParseColor(string? value, bool allowNone)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            return allowNone ? DrawingColor.Transparent : throw new ArgumentException("A gradient color cannot be none.");
        }

        if (value[0] != '#')
        {
            throw new FormatException($"Unsupported vector color '{value}'.");
        }

        string hex = value.AsSpan(1).ToString();
        if (hex.Length == 3)
        {
            return new DrawingColor(Convert.ToInt32(new string(hex[0], 2), 16) / 255f,
                Convert.ToInt32(new string(hex[1], 2), 16) / 255f,
                Convert.ToInt32(new string(hex[2], 2), 16) / 255f).SrgbToLinear();
        }

        if (hex.Length == 6)
        {
            int rgb = Convert.ToInt32(hex, 16);
            return new DrawingColor(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f,
                (rgb & 255) / 255f).SrgbToLinear();
        }

        if (hex.Length == 8)
        {
            uint rgba = Convert.ToUInt32(hex, 16);
            return DrawingColor.FromRgba8Straight(rgba).SrgbToLinear();
        }

        throw new FormatException($"Unsupported vector color '{value}'.");
    }

    private static int FindCel(PreparedCel[] cels, int frame)
    {
        int low = 0;
        int high = cels.Length;
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            if (cels[middle].Frame <= frame)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low - 1;
    }

    private static PoseSample SamplePose(PreparedLayer layer, int frame)
    {
        PreparedPose[] poses = layer.Poses;
        if (poses.Length == 0)
        {
            return new PoseSample(VectorTransform2D.Identity, Vector2.Zero, false);
        }

        int index = FindPose(poses, frame);
        if (index < 0)
        {
            index = 0;
        }

        PreparedPose from = poses[index];
        int steppedFrame = from.Frame + ((Math.Max(frame, from.Frame) - from.Frame) / layer.Step) * layer.Step;
        if (index + 1 >= poses.Length || from.Hold || steppedFrame <= from.Frame)
        {
            return new PoseSample(from.Transform, from.Pivot, from.Hidden);
        }

        PreparedPose to = poses[index + 1];
        float amount = Math.Clamp((steppedFrame - from.Frame) / (float)(to.Frame - from.Frame), 0, 1);
        amount = ApplyEase(amount, from.Ease);
        float sampleTime = (from.Frame + (to.Frame - from.Frame) * amount) / (float)layer.FramesPerSecond;
        Vector2 position = from.Controls is null
            ? layer.Timeline.Timeline.SampleVector2(layer.Timeline.PositionTrack, sampleTime)
            : Cubic(from.Transform.Position, new(from.Controls[0], from.Controls[1]),
                new(from.Controls[2], from.Controls[3]), to.Transform.Position, amount);
        float rotationDelta = RotationDelta(from.Angle, to.Angle, from.Rotation);
        VectorTransform2D transform = new(position, (from.Angle + rotationDelta * amount) * (MathF.PI / 180),
            layer.Timeline.Timeline.SampleVector2(layer.Timeline.ScaleTrack, sampleTime),
            layer.Timeline.Timeline.SampleFloat(layer.Timeline.OpacityTrack, sampleTime));
        Vector2 pivot = layer.Timeline.Timeline.SampleVector2(layer.Timeline.PivotTrack, sampleTime);
        return new PoseSample(transform, pivot, from.Hidden);
    }

    private static int FindPose(PreparedPose[] poses, int frame)
    {
        int low = 0, high = poses.Length;
        while (low < high)
        {
            int middle = low + ((high - low) >> 1);
            if (poses[middle].Frame <= frame)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low - 1;
    }

    private static DrawingColor Lerp(DrawingColor a, DrawingColor b, float amount) =>
        new(float.Lerp(a.R, b.R, amount), float.Lerp(a.G, b.G, amount),
            float.Lerp(a.B, b.B, amount), float.Lerp(a.A, b.A, amount));

    private static Vector2 Cubic(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float t)
    {
        float u = 1 - t;
        return u * u * u * p0 + 3 * u * u * t * p1 + 3 * u * t * t * p2 + t * t * t * p3;
    }

    private static float Cubic(float p0, float p1, float p2, float p3, float t)
    {
        float u = 1 - t;
        return u * u * u * p0 + 3 * u * u * t * p1 + 3 * u * t * t * p2 + t * t * t * p3;
    }

    private static float RotationDelta(float from, float to, string mode)
    {
        float delta = to - from;
        return mode switch
        {
            "cw" => delta < 0 ? delta + 360 * MathF.Ceiling(-delta / 360) : delta,
            "ccw" => delta > 0 ? delta - 360 * MathF.Ceiling(delta / 360) : delta,
            "direct" => delta,
            _ => MathF.IEEERemainder(delta, 360)
        };
    }

    private static float ApplyEase(float amount, float[]? ease)
    {
        if (ease is null || amount is <= 0 or >= 1)
        {
            return amount;
        }

        float low = 0, high = 1, t = amount;
        for (int i = 0; i < 8; i++)
        {
            float x = Cubic(0, ease[0], ease[2], 1, t);
            if (x < amount)
            {
                low = t;
            }
            else
            {
                high = t;
            }

            t = (low + high) * .5f;
        }

        return Cubic(0, ease[1], ease[3], 1, t);
    }

    private static PreparedPose[] PreparePoses(VectorLayer layer)
    {
        PreparedPose[] poses = new PreparedPose[layer.Poses.Count];
        for (int i = 0; i < poses.Length; i++)
        {
            VectorPose pose = layer.Poses[i];
            float[]? ease = CopyFour(pose.Ease, "pose ease");
            float[]? controls = CopyFour(pose.Controls, "motion controls");
            poses[i] = new PreparedPose(pose.Frame, new VectorTransform2D(
                new Vector2(pose.X, pose.Y), pose.Angle * (MathF.PI / 180),
                new Vector2(pose.ScaleX, pose.ScaleY), pose.Opacity), pose.Angle, pose.Rotation,
                new Vector2(pose.PivotX, pose.PivotY), controls, ease, pose.Hold, pose.Hidden);
        }

        return poses;
    }

    private static PreparedTimeline PrepareTimeline(PreparedPose[] poses, int framesPerSecond)
    {
        AnimationTimeline timeline = new();
        Vector2Curve positions = new();
        Vector2Curve scales = new();
        Vector2Curve pivots = new();
        FloatCurve opacities = new();
        for (int i = 0; i < poses.Length; i++)
        {
            PreparedPose pose = poses[i];
            float time = pose.Frame / (float)framesPerSecond;
            CurveInterpolationMode interpolation = pose.Hold
                ? CurveInterpolationMode.Step
                : CurveInterpolationMode.Linear;
            positions.AddKey(time, pose.Transform.Position, interpolation);
            scales.AddKey(time, pose.Transform.Scale, interpolation);
            pivots.AddKey(time, pose.Pivot, interpolation);
            opacities.AddKey(time, pose.Transform.Opacity, interpolation);
        }

        return new PreparedTimeline(timeline,
            timeline.AddVector2Track("position", positions),
            timeline.AddVector2Track("scale", scales),
            timeline.AddVector2Track("pivot", pivots),
            timeline.AddFloatTrack("opacity", opacities));
    }

    private static float[]? CopyFour(float[]? values, string description)
    {
        _ = description;
        return values is null ? null : (float[])values.Clone();
    }

    private sealed class PreparedArtwork(string id, PreparedLayer[] layers)
    {
        internal string Id { get; } = id;
        internal PreparedLayer[] Layers { get; } = layers;
    }

    private sealed class PreparedLayer(string id, int step, PreparedCel[] cels, PreparedPose[] poses,
        PreparedTimeline timeline, int framesPerSecond)
    {
        internal string Id { get; } = id;
        internal int Step { get; } = step;
        internal PreparedCel[] Cels { get; } = cels;
        internal PreparedPose[] Poses { get; } = poses;
        internal PreparedTimeline Timeline { get; } = timeline;
        internal int FramesPerSecond { get; } = framesPerSecond;
    }

    private sealed class PreparedCel(int frame, float[]? ease, bool tween, PreparedVisual visual,
        int[]? correspondence, int normalize)
    {
        internal int Frame { get; } = frame;
        internal float[]? Ease { get; } = ease;
        internal bool Tween { get; } = tween;
        internal PreparedVisual Visual { get; } = visual;
        internal PreparedVisual[]? TweenVisuals { get; set; }
        internal int[]? Correspondence { get; } = correspondence;
        internal int Normalize { get; } = normalize;
    }

    private sealed class PreparedVisual
    {
        internal PreparedVisual(DrawingPath? path, DrawingPath? imagePath, string? childId,
            IDrawingImage? image, DrawingBrush fillBrush,
            DrawingBrush? strokeBrush, DrawingStrokeStyle? strokeStyle, DrawingColor? fillColor = null,
            DrawingColor? strokeColor = null, bool isGradient = false, Vector2 gradientStart = default,
            Vector2 gradientEnd = default, DrawingColor? gradientEndColor = null, float strokeWidth = 0)
        {
            Path = path;
            ImagePath = imagePath;
            ChildId = childId;
            Image = image;
            FillBrush = fillBrush;
            StrokeBrush = strokeBrush;
            StrokeStyle = strokeStyle;
            FillColor = fillColor ?? fillBrush.Color;
            StrokeColor = strokeColor ?? strokeBrush?.Color ?? DrawingColor.Transparent;
            IsGradient = isGradient;
            GradientStart = gradientStart;
            GradientEnd = gradientEnd;
            GradientEndColor = gradientEndColor ?? FillColor;
            StrokeWidth = strokeWidth != 0 ? strokeWidth : strokeStyle?.Width ?? 0;
        }

        internal DrawingPath? Path { get; }
        internal DrawingPath? ImagePath { get; }
        internal string? ChildId { get; }
        internal IDrawingImage? Image { get; }
        internal DrawingBrush FillBrush { get; }
        internal DrawingBrush? StrokeBrush { get; }
        internal DrawingStrokeStyle? StrokeStyle { get; }
        internal DrawingColor FillColor { get; }
        internal DrawingColor StrokeColor { get; }
        internal bool IsGradient { get; }
        internal Vector2 GradientStart { get; }
        internal Vector2 GradientEnd { get; }
        internal DrawingColor GradientEndColor { get; }
        internal float StrokeWidth { get; }
    }

    private sealed class PreparedShot(PreparedArtwork root, int frames)
    {
        internal string RootId { get; } = root.Id;
        internal PreparedArtwork? Root { get; set; } = root;
        internal int Frames { get; } = frames;
        internal string[] FrameSymbols { get; set; } = [];
    }

    private sealed class PreparedPose(int frame, VectorTransform2D transform, float angle, string rotation,
        Vector2 pivot, float[]? controls, float[]? ease, bool hold, bool hidden)
    {
        internal int Frame { get; } = frame;
        internal VectorTransform2D Transform { get; } = transform;
        internal float Angle { get; } = angle;
        internal string Rotation { get; } = rotation;
        internal Vector2 Pivot { get; } = pivot;
        internal float[]? Controls { get; } = controls;
        internal float[]? Ease { get; } = ease;
        internal bool Hold { get; } = hold;
        internal bool Hidden { get; } = hidden;
    }

    private readonly record struct PoseSample(VectorTransform2D Transform, Vector2 Pivot, bool Hidden);
    private readonly record struct PreparedTimeline(
        AnimationTimeline Timeline,
        int PositionTrack,
        int ScaleTrack,
        int PivotTrack,
        int OpacityTrack);
    private readonly record struct FrameVariantKey(string RootId, int Frame);
}
