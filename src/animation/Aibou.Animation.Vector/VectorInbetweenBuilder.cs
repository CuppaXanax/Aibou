using System.Numerics;
using Aibou.Drawing;

namespace Aibou.Animation.Vector;

/// <summary>Authors named contour inbetweens and bakes them into the existing vector-symbol playback format.</summary>
/// <remarks>All path coordinates and landmark distances use top-left-origin drawing pixels.</remarks>
public sealed class VectorInbetweenBuilder
{
    private const float VisibilityBoundaryEpsilonInFrames = 0.001f;
    private const int MaximumSamplesPerLandmarkSpan = 256;
    private const int MaximumResampledContourPoints = 4096;

    private readonly string _symbolName;
    private readonly float _width;
    private readonly float _height;
    private readonly int _framesPerSecond;
    private readonly int _frameCount;
    private readonly List<AuthoredElement> _elements = [];
    private readonly Dictionary<string, List<VectorTransformKeyframe[]>> _opacityTracks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string[]> _groups = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ContourSpec> _contours = new(StringComparer.Ordinal);
    private readonly HashSet<string> _elementNames = new(StringComparer.Ordinal);
    private readonly HashSet<string> _visibilityGroups = new(StringComparer.Ordinal);
    private bool _baked;

    /// <summary>Creates an authoring plan for a named symbol and its frame-quantized playback.</summary>
    public VectorInbetweenBuilder(string symbolName, float width, float height, int framesPerSecond, int frameCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(symbolName);
        if (!float.IsFinite(width) || width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        if (!float.IsFinite(height) || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(framesPerSecond);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameCount);
        _symbolName = symbolName;
        _width = width;
        _height = height;
        _framesPerSecond = framesPerSecond;
        _frameCount = frameCount;
    }

    /// <summary>Adds a named source-to-target contour correspondence.</summary>
    /// <param name="name">Unique contour/element name used to bind landmarks and visibility.</param>
    /// <param name="start">Source contour in top-left pixel coordinates.</param>
    /// <param name="end">Target contour in top-left pixel coordinates.</param>
    /// <param name="fill">Fill used at every inbetween.</param>
    /// <param name="startFrame">First frame of the tween.</param>
    /// <param name="endFrame">Last frame of the tween; defaults to the symbol's last frame.</param>
    /// <param name="samplesPerLandmarkSpan">Arc-length intervals used when endpoints need topology normalization.</param>
    /// <param name="stroke">Optional stroke used at every inbetween.</param>
    /// <param name="strokeStyle">Optional stroke style.</param>
    public VectorInbetweenBuilder AddContour(string name, DrawingPath start, DrawingPath end, DrawingBrush fill,
        int startFrame = 0, int? endFrame = null, int samplesPerLandmarkSpan = 16,
        DrawingBrush? stroke = null, DrawingStrokeStyle? strokeStyle = null)
    {
        EnsureEditable();
        ValidateName(name, nameof(name));
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(end);
        ArgumentNullException.ThrowIfNull(fill);
        int actualEndFrame = endFrame ?? (_frameCount - 1);
        ValidateTweenFrames(startFrame, actualEndFrame, nameof(startFrame));
        ValidateSampleCount(samplesPerLandmarkSpan);
        ValidateCorrespondencePaths(start, end);

        RegisterGroup(name, [name]);
        ContourSpec contour = new(name, start, end, fill, startFrame, actualEndFrame,
            samplesPerLandmarkSpan, stroke, strokeStyle ?? new DrawingStrokeStyle());
        _contours.Add(name, contour);
        _elements.Add(new AuthoredElement(name, start, fill, stroke, contour.StrokeStyle, contour));
        return this;
    }

    /// <summary>Adds a named pair of arc-length landmarks that must correspond during contour resampling.</summary>
    /// <param name="contourName">Name previously supplied to <see cref="AddContour"/> or <see cref="AddPartialContour"/>.</param>
    /// <param name="landmarkName">Unique descriptive landmark name within this correspondence.</param>
    /// <param name="startFraction">Normalized source distance in (0, 1).</param>
    /// <param name="endFraction">Normalized target distance in (0, 1).</param>
    /// <remarks>Landmarks are ordered by source fraction; target fractions must follow the same contour direction.</remarks>
    public VectorInbetweenBuilder AddLandmark(string contourName, string landmarkName, float startFraction, float endFraction)
    {
        EnsureEditable();
        ValidateName(contourName, nameof(contourName));
        ValidateName(landmarkName, nameof(landmarkName));
        if (!_contours.TryGetValue(contourName, out ContourSpec? contour))
        {
            throw new ArgumentException($"Unknown contour '{contourName}'.", nameof(contourName));
        }

        ValidateInteriorFraction(startFraction, nameof(startFraction));
        ValidateInteriorFraction(endFraction, nameof(endFraction));
        if (contour.Landmarks.Any(item => string.Equals(item.Name, landmarkName, StringComparison.Ordinal)))
        {
            throw new ArgumentException($"Duplicate landmark '{landmarkName}' on contour '{contourName}'.", nameof(landmarkName));
        }

        if (((long)contour.Landmarks.Count + 2) * contour.SamplesPerLandmarkSpan + 1 > MaximumResampledContourPoints)
        {
            throw new ArgumentOutOfRangeException(nameof(landmarkName), "Landmarks would exceed the contour resampling limit.");
        }

        Landmark candidate = new(landmarkName, startFraction, endFraction);
        Landmark[] ordered = contour.Landmarks.Append(candidate).OrderBy(item => item.StartFraction).ToArray();
        float previousStart = 0;
        float previousEnd = 0;
        foreach (Landmark landmark in ordered)
        {
            if (landmark.StartFraction <= previousStart || landmark.EndFraction <= previousEnd)
            {
                throw new ArgumentException("Landmarks must be strictly increasing on both endpoints.", nameof(endFraction));
            }
            previousStart = landmark.StartFraction;
            previousEnd = landmark.EndFraction;
        }

        contour.Landmarks.Add(candidate);
        return this;
    }

    /// <summary>Adds a tween for only the selected source and target contour intervals.</summary>
    /// <param name="name">Unique contour/element name.</param>
    /// <param name="start">Source contour.</param>
    /// <param name="end">Target contour.</param>
    /// <param name="startFromFraction">Source interval start, normalized by contour length.</param>
    /// <param name="startToFraction">Source interval end, normalized by contour length.</param>
    /// <param name="endFromFraction">Target interval start, normalized by contour length.</param>
    /// <param name="endToFraction">Target interval end, normalized by contour length.</param>
    /// <param name="fill">Fill used at every inbetween.</param>
    /// <param name="startFrame">First frame of the tween.</param>
    /// <param name="endFrame">Last frame of the tween; defaults to the symbol's last frame.</param>
    /// <param name="samplesPerLandmarkSpan">Arc-length intervals used when endpoints need topology normalization.</param>
    /// <param name="stroke">Optional stroke used at every inbetween.</param>
    /// <param name="strokeStyle">Optional stroke style.</param>
    /// <remarks>The extracted portions are open paths, and the unselected remainder is not included. Author other pieces separately when the full contour must remain visible; use partial tweens with stroked contours or independently closed fill regions.</remarks>
    public VectorInbetweenBuilder AddPartialContour(string name, DrawingPath start, DrawingPath end,
        float startFromFraction, float startToFraction, float endFromFraction, float endToFraction,
        DrawingBrush fill, int startFrame = 0, int? endFrame = null, int samplesPerLandmarkSpan = 16,
        DrawingBrush? stroke = null, DrawingStrokeStyle? strokeStyle = null)
    {
        EnsureEditable();
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(end);
        ValidateInteriorOrBoundaryFraction(startFromFraction, nameof(startFromFraction));
        ValidateInteriorOrBoundaryFraction(startToFraction, nameof(startToFraction));
        ValidateInteriorOrBoundaryFraction(endFromFraction, nameof(endFromFraction));
        ValidateInteriorOrBoundaryFraction(endToFraction, nameof(endToFraction));
        if (startFromFraction >= startToFraction || endFromFraction >= endToFraction)
        {
            throw new ArgumentException("Partial contour ranges must be increasing and cannot wrap across the contour seam.");
        }

        DrawingPath startPart = VectorContourSplitter.Extract(start, startFromFraction, startToFraction);
        DrawingPath endPart = VectorContourSplitter.Extract(end, endFromFraction, endToFraction);
        return AddContour(name, startPart, endPart, fill, startFrame, endFrame,
            samplesPerLandmarkSpan, stroke, strokeStyle);
    }

    /// <summary>Sets a group's explicit half-open visible frame range.</summary>
    /// <param name="name">Contour or topology-transition group name.</param>
    /// <param name="visibleFromFrame">First visible frame, inclusive.</param>
    /// <param name="visibleUntilFrameExclusive">First hidden frame; may equal the symbol's frame count.</param>
    /// <remarks>Visibility is baked as opacity keys. Transitions occupy less than one frame so authored frame samples are exact.</remarks>
    public VectorInbetweenBuilder SetVisibility(string name, int visibleFromFrame, int visibleUntilFrameExclusive)
    {
        EnsureEditable();
        ValidateName(name, nameof(name));
        if (!_groups.TryGetValue(name, out string[]? elementNames))
        {
            throw new ArgumentException($"Unknown authored element group '{name}'.", nameof(name));
        }

        if (visibleFromFrame < 0 || visibleUntilFrameExclusive > _frameCount ||
            visibleFromFrame >= visibleUntilFrameExclusive)
        {
            throw new ArgumentOutOfRangeException(nameof(visibleFromFrame),
                $"Visibility must be a non-empty frame range in [0, {_frameCount}].");
        }

        if (!_visibilityGroups.Add(name))
        {
            throw new ArgumentException($"Visibility is already set for '{name}'.", nameof(name));
        }

        VectorTransformKeyframe[] keys = CreateVisibilityKeys(visibleFromFrame, visibleUntilFrameExclusive);
        if (keys.Length > 0)
        {
            foreach (string elementName in elementNames)
            {
                AddOpacityTrack(elementName, keys);
            }
        }

        return this;
    }

    /// <summary>Adds a static path that emerges from zero to full opacity.</summary>
    /// <param name="name">Unique element/group name.</param>
    /// <param name="path">Path geometry in top-left pixel coordinates.</param>
    /// <param name="fill">Path fill.</param>
    /// <param name="startFrame">First frame of the emergence.</param>
    /// <param name="durationFrames">Positive number of frame intervals to reach full opacity.</param>
    /// <param name="stroke">Optional stroke.</param>
    /// <param name="strokeStyle">Optional stroke style.</param>
    public VectorInbetweenBuilder AddEmergence(string name, DrawingPath path, DrawingBrush fill,
        int startFrame, int durationFrames, DrawingBrush? stroke = null, DrawingStrokeStyle? strokeStyle = null)
    {
        EnsureEditable();
        ValidateFadeFrames(startFrame, durationFrames);
        AddStaticElement(name, path, fill, stroke, strokeStyle);
        float start = startFrame / (float)_framesPerSecond;
        float end = (startFrame + durationFrames) / (float)_framesPerSecond;
        AddOpacityTrack(name,
        [
            OpacityKey(start, 0),
            OpacityKey(end, 1)
        ]);
        return this;
    }

    /// <summary>Adds a static path that disappears from full opacity to zero.</summary>
    /// <param name="name">Unique element/group name.</param>
    /// <param name="path">Path geometry in top-left pixel coordinates.</param>
    /// <param name="fill">Path fill.</param>
    /// <param name="startFrame">First frame of the disappearance.</param>
    /// <param name="durationFrames">Positive number of frame intervals to reach zero opacity.</param>
    /// <param name="stroke">Optional stroke.</param>
    /// <param name="strokeStyle">Optional stroke style.</param>
    public VectorInbetweenBuilder AddDisappearance(string name, DrawingPath path, DrawingBrush fill,
        int startFrame, int durationFrames, DrawingBrush? stroke = null, DrawingStrokeStyle? strokeStyle = null)
    {
        EnsureEditable();
        ValidateFadeFrames(startFrame, durationFrames);
        AddStaticElement(name, path, fill, stroke, strokeStyle);
        float start = startFrame / (float)_framesPerSecond;
        float end = (startFrame + durationFrames) / (float)_framesPerSecond;
        AddOpacityTrack(name,
        [
            OpacityKey(start, 1),
            OpacityKey(end, 0)
        ]);
        return this;
    }

    /// <summary>Crossfades between paths whose topology or contour count changes.</summary>
    /// <param name="name">Unique group name used to bind explicit visibility.</param>
    /// <param name="outgoingPath">Path shown before the transition.</param>
    /// <param name="incomingPath">Path shown after the transition; topology may differ.</param>
    /// <param name="outgoingFill">Outgoing path fill.</param>
    /// <param name="incomingFill">Incoming path fill.</param>
    /// <param name="startFrame">First transition frame.</param>
    /// <param name="durationFrames">Positive number of frame intervals in the crossfade.</param>
    /// <remarks>This is an opacity crossfade, not a geometric morph. The two paths are baked as ordinary named vector elements.</remarks>
    public VectorInbetweenBuilder AddTopologyTransition(string name, DrawingPath outgoingPath, DrawingPath incomingPath,
        DrawingBrush outgoingFill, DrawingBrush incomingFill, int startFrame, int durationFrames)
    {
        EnsureEditable();
        ValidateName(name, nameof(name));
        ArgumentNullException.ThrowIfNull(outgoingPath);
        ArgumentNullException.ThrowIfNull(incomingPath);
        ArgumentNullException.ThrowIfNull(outgoingFill);
        ArgumentNullException.ThrowIfNull(incomingFill);
        ValidateFadeFrames(startFrame, durationFrames);
        string outgoingName = name + ".out";
        string incomingName = name + ".in";
        RegisterGroup(name, [outgoingName, incomingName]);
        AddElement(outgoingName, outgoingPath, outgoingFill, null, new DrawingStrokeStyle(), null);
        AddElement(incomingName, incomingPath, incomingFill, null, new DrawingStrokeStyle(), null);
        float start = startFrame / (float)_framesPerSecond;
        float end = (startFrame + durationFrames) / (float)_framesPerSecond;
        AddOpacityTrack(outgoingName,
        [
            OpacityKey(start, 1),
            OpacityKey(end, 0)
        ]);
        AddOpacityTrack(incomingName,
        [
            OpacityKey(start, 0),
            OpacityKey(end, 1)
        ]);
        return this;
    }

    /// <summary>Bakes the authored geometry and keys into an ordinary <see cref="VectorSymbol"/>.</summary>
    /// <remarks>Pass the result to <see cref="VectorMovie"/>; no additional playback runtime is introduced.</remarks>
    public VectorSymbol Bake()
    {
        EnsureEditable();
        VectorSymbol symbol = new(_symbolName, _width, _height, _framesPerSecond, _frameCount);
        foreach (AuthoredElement element in _elements)
        {
            DrawingPath path = element.Path;
            VectorPathMorph? morph = null;
            if (element.Contour is ContourSpec contour)
            {
                (DrawingPath morphStart, DrawingPath morphEnd) = PrepareCorrespondence(contour);
                morph = new VectorPathMorph(morphStart, morphEnd,
                    contour.StartFrame / (float)_framesPerSecond,
                    contour.EndFrame / (float)_framesPerSecond);
                path = morphStart;
            }

            symbol.Add(new VectorPathElement(path, element.Fill, VectorTransform2D.Identity)
            {
                Name = element.Name,
                Stroke = element.Stroke,
                StrokeStyle = element.StrokeStyle,
                Morph = morph
            });
        }

        foreach (KeyValuePair<string, List<VectorTransformKeyframe[]>> opacity in _opacityTracks)
        {
            VectorTransformKeyframe[] keys = ComposeOpacityKeys(opacity.Key, opacity.Value);
            symbol.Animate(new VectorTransformTrack(opacity.Key, keys));
        }

        _baked = true;
        return symbol;
    }

    private void AddOpacityTrack(string name, VectorTransformKeyframe[] keys)
    {
        if (!_opacityTracks.TryGetValue(name, out List<VectorTransformKeyframe[]>? tracks))
        {
            tracks = [];
            _opacityTracks.Add(name, tracks);
        }
        tracks.Add(keys);
    }

    private static VectorTransformKeyframe[] ComposeOpacityKeys(string name, List<VectorTransformKeyframe[]> tracks)
    {
        if (tracks.Count == 1)
        {
            return tracks[0];
        }

        SortedSet<float> times = [];
        VectorTransformTrack[] samplers = new VectorTransformTrack[tracks.Count];
        for (int i = 0; i < tracks.Count; i++)
        {
            samplers[i] = new VectorTransformTrack(name, tracks[i]);
            foreach (VectorTransformKeyframe key in tracks[i])
            {
                times.Add(key.Time);
            }
        }

        VectorTransformKeyframe[] composed = new VectorTransformKeyframe[times.Count];
        int index = 0;
        foreach (float time in times)
        {
            float opacity = 1;
            foreach (VectorTransformTrack sampler in samplers)
            {
                opacity *= sampler.Sample(time).Opacity;
            }
            composed[index++] = OpacityKey(time, opacity);
        }
        return composed;
    }

    private void AddStaticElement(string name, DrawingPath path, DrawingBrush fill,
        DrawingBrush? stroke, DrawingStrokeStyle? strokeStyle)
    {
        ValidateName(name, nameof(name));
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(fill);
        RegisterGroup(name, [name]);
        AddElement(name, path, fill, stroke, strokeStyle ?? new DrawingStrokeStyle(), null);
    }

    private void AddElement(string name, DrawingPath path, DrawingBrush fill,
        DrawingBrush? stroke, DrawingStrokeStyle strokeStyle, ContourSpec? contour)
    {
        if (!_elementNames.Add(name))
        {
            throw new ArgumentException($"Duplicate vector element name '{name}'.", nameof(name));
        }

        _elements.Add(new AuthoredElement(name, path, fill, stroke, strokeStyle, contour));
    }

    private void RegisterGroup(string name, string[] elementNames)
    {
        if (_groups.ContainsKey(name) || _elementNames.Contains(name))
        {
            throw new ArgumentException($"Duplicate authored element name '{name}'.", nameof(name));
        }

        HashSet<string> pending = new(StringComparer.Ordinal);
        foreach (string elementName in elementNames)
        {
            if (!pending.Add(elementName) || _elementNames.Contains(elementName) || _groups.ContainsKey(elementName))
            {
                throw new ArgumentException($"Duplicate vector element name '{elementName}'.", nameof(elementNames));
            }
        }

        _groups.Add(name, elementNames);
    }

    private VectorTransformKeyframe[] CreateVisibilityKeys(int startFrame, int endFrameExclusive)
    {
        if (startFrame == 0 && endFrameExclusive == _frameCount)
        {
            return [];
        }

        List<VectorTransformKeyframe> keys = [];
        if (startFrame == 0)
        {
            keys.Add(OpacityKey(0, 1));
        }
        else
        {
            keys.Add(OpacityKey(0, 0));
            keys.Add(OpacityKey((startFrame - VisibilityBoundaryEpsilonInFrames) / _framesPerSecond, 0));
            keys.Add(OpacityKey(startFrame / (float)_framesPerSecond, 1));
        }

        if (endFrameExclusive < _frameCount)
        {
            keys.Add(OpacityKey((endFrameExclusive - VisibilityBoundaryEpsilonInFrames) / _framesPerSecond, 1));
            keys.Add(OpacityKey(endFrameExclusive / (float)_framesPerSecond, 0));
        }

        return keys.ToArray();
    }

    private static (DrawingPath Start, DrawingPath End) PrepareCorrespondence(ContourSpec contour)
    {
        if (contour.Landmarks.Count == 0 &&
            contour.Start.Verbs.Span.SequenceEqual(contour.End.Verbs.Span) &&
            contour.Start.Points.Length == contour.End.Points.Length)
        {
            return (contour.Start, contour.End);
        }

        Landmark[] landmarks = contour.Landmarks.OrderBy(item => item.StartFraction).ToArray();
        float previousStartFraction = 0;
        float previousEndFraction = 0;
        foreach (Landmark landmark in landmarks)
        {
            if (landmark.StartFraction <= previousStartFraction || landmark.StartFraction >= 1 ||
                landmark.EndFraction <= previousEndFraction || landmark.EndFraction >= 1)
            {
                throw new ArgumentException(
                    $"Landmarks on contour '{contour.Name}' must be strictly increasing on both endpoints.",
                    nameof(contour));
            }

            previousStartFraction = landmark.StartFraction;
            previousEndFraction = landmark.EndFraction;
        }

        DrawingPathMeasurer startMeasurer = new(contour.Start);
        DrawingPathMeasurer endMeasurer = new(contour.End);
        if (startMeasurer.TotalLength <= 0 || endMeasurer.TotalLength <= 0)
        {
            throw new ArgumentException($"Contour '{contour.Name}' has zero length and cannot be tweened.", nameof(contour));
        }

        float[] startMarks = new float[landmarks.Length + 2];
        float[] endMarks = new float[landmarks.Length + 2];
        startMarks[0] = endMarks[0] = 0;
        for (int i = 0; i < landmarks.Length; i++)
        {
            startMarks[i + 1] = landmarks[i].StartFraction;
            endMarks[i + 1] = landmarks[i].EndFraction;
        }
        startMarks[^1] = endMarks[^1] = 1;

        DrawingPathBuilder startBuilder = new() { FillRule = contour.Start.FillRule };
        DrawingPathBuilder endBuilder = new() { FillRule = contour.End.FillRule };
        bool firstStart = true;
        bool firstEnd = true;
        for (int span = 0; span < startMarks.Length - 1; span++)
        {
            for (int sample = 0; sample < contour.SamplesPerLandmarkSpan; sample++)
            {
                float local = sample / (float)contour.SamplesPerLandmarkSpan;
                Append(startMeasurer, float.Lerp(startMarks[span], startMarks[span + 1], local), startBuilder, ref firstStart);
                Append(endMeasurer, float.Lerp(endMarks[span], endMarks[span + 1], local), endBuilder, ref firstEnd);
            }
        }

        Append(startMeasurer, 1, startBuilder, ref firstStart);
        Append(endMeasurer, 1, endBuilder, ref firstEnd);
        if (contour.StartIsClosed)
        {
            startBuilder.Close();
            endBuilder.Close();
        }

        return (startBuilder.Build(), endBuilder.Build());

        static void Append(DrawingPathMeasurer measurer, float fraction, DrawingPathBuilder builder,
            ref bool isFirst)
        {
            if (!measurer.SampleAtNormalized(fraction, out Vector2 position, out _))
            {
                throw new ArgumentException("A contour could not be sampled at normalized distance.");
            }

            if (isFirst)
            {
                builder.MoveTo(position);
                isFirst = false;
            }
            else
            {
                builder.LineTo(position);
            }
        }
    }

    private void ValidateFadeFrames(int startFrame, int durationFrames)
    {
        if (startFrame < 0 || startFrame >= _frameCount || durationFrames <= 0 ||
            (long)startFrame + durationFrames > _frameCount - 1L)
        {
            throw new ArgumentOutOfRangeException(nameof(startFrame),
                $"A fade needs positive duration and must finish within playable frames [0, {_frameCount - 1}].");
        }
    }

    private void ValidateTweenFrames(int startFrame, int endFrame, string parameterName)
    {
        if (startFrame < 0 || endFrame >= _frameCount || endFrame <= startFrame)
        {
            throw new ArgumentOutOfRangeException(parameterName,
                $"A tween needs increasing frames in [0, {_frameCount - 1}].");
        }
    }

    private static void ValidateCorrespondencePaths(DrawingPath start, DrawingPath end)
    {
        if (start.FillRule != end.FillRule)
        {
            throw new ArgumentException("Corresponding contour fill rules must match; use a topology transition for differing fill rules.", nameof(end));
        }

        DrawingContour[] startContours = DrawingPathFlattener.Flatten(start);
        DrawingContour[] endContours = DrawingPathFlattener.Flatten(end);
        if (startContours.Length != 1 || endContours.Length != 1)
        {
            throw new ArgumentException("A contour correspondence requires exactly one contour at each endpoint.", nameof(end));
        }

        if (startContours[0].IsClosed != endContours[0].IsClosed)
        {
            throw new ArgumentException("Corresponding contours must both be open or both closed; use a topology transition when closure changes.", nameof(end));
        }

        if (new DrawingPathMeasurer(start).TotalLength <= 0 || new DrawingPathMeasurer(end).TotalLength <= 0)
        {
            throw new ArgumentException("Corresponding contours must have non-zero length.", nameof(end));
        }
    }

    private static void ValidateSampleCount(int samplesPerLandmarkSpan)
    {
        if (samplesPerLandmarkSpan < 2 || samplesPerLandmarkSpan > MaximumSamplesPerLandmarkSpan)
        {
            throw new ArgumentOutOfRangeException(nameof(samplesPerLandmarkSpan),
                $"Samples per landmark span must be in [2, {MaximumSamplesPerLandmarkSpan}].");
        }
    }

    private static void ValidateInteriorFraction(float fraction, string parameterName)
    {
        if (!float.IsFinite(fraction) || fraction <= 0 || fraction >= 1)
        {
            throw new ArgumentOutOfRangeException(parameterName, "Landmark fractions must be finite and inside (0, 1).");
        }
    }

    private static void ValidateInteriorOrBoundaryFraction(float fraction, string parameterName)
    {
        if (!float.IsFinite(fraction) || fraction < 0 || fraction > 1)
        {
            throw new ArgumentOutOfRangeException(parameterName, "Contour fractions must be finite and in [0, 1].");
        }
    }

    private static void ValidateName(string name, string parameterName) =>
        ArgumentException.ThrowIfNullOrWhiteSpace(name, parameterName);

    private static VectorTransformKeyframe OpacityKey(float time, float opacity) =>
        new(time, new VectorTransform2D(Vector2.Zero, 0, Vector2.One, opacity));

    private void EnsureEditable()
    {
        if (_baked)
        {
            throw new InvalidOperationException("A baked inbetween builder cannot be edited or baked again.");
        }
    }

    private sealed class ContourSpec(string name, DrawingPath start, DrawingPath end, DrawingBrush fill,
        int startFrame, int endFrame, int samplesPerLandmarkSpan, DrawingBrush? stroke,
        DrawingStrokeStyle strokeStyle)
    {
        public string Name { get; } = name;
        public DrawingPath Start { get; } = start;
        public DrawingPath End { get; } = end;
        public DrawingBrush Fill { get; } = fill;
        public int StartFrame { get; } = startFrame;
        public int EndFrame { get; } = endFrame;
        public int SamplesPerLandmarkSpan { get; } = samplesPerLandmarkSpan;
        public DrawingBrush? Stroke { get; } = stroke;
        public DrawingStrokeStyle StrokeStyle { get; } = strokeStyle;
        public bool StartIsClosed { get; } = DrawingPathFlattener.Flatten(start)[0].IsClosed;
        public List<Landmark> Landmarks { get; } = [];
    }

    private sealed record AuthoredElement(string Name, DrawingPath Path, DrawingBrush Fill,
        DrawingBrush? Stroke, DrawingStrokeStyle StrokeStyle, ContourSpec? Contour);
    private readonly record struct Landmark(string Name, float StartFraction, float EndFraction);
}
