using System.Numerics;
using Aibou.Drawing;

namespace Aibou.Animation.Vector;

/// <summary>Validated vector-symbol composition with deterministic drawing and C# frame events.</summary>
public sealed class VectorMovie
{
    private const int DefaultMaximumPreparedMorphSamples = 16_384;
    private const int DefaultMaximumPreparedGlyphRuns = 16_384;
    private readonly Dictionary<string, VectorSymbol> _symbols;
    private readonly Dictionary<(VectorSymbol Symbol, VectorPathElement Element), DrawingPath[]> _preparedPathSamples;
    private readonly Dictionary<(VectorSymbol Symbol, VectorPathElement Element), DrawingStrokeStyle[]> _preparedStrokeStyles;
    private readonly Dictionary<(VectorSymbol Symbol, VectorTextElement Element), PreparedGlyphRuns> _preparedGlyphRuns;
    private readonly IReadOnlyDictionary<string, VectorSymbol> _symbolView;

    /// <summary>Creates a movie, validates nested-symbol cycles and animation bindings, then publishes its symbols.</summary>
    public VectorMovie(IEnumerable<VectorSymbol> symbols)
        : this(symbols, DefaultMaximumPreparedMorphSamples)
    {
    }

    /// <summary>
    /// Creates a movie and prepares frame-quantized path and stroke samples, rejecting aggregate counts above the supplied limit.
    /// </summary>
    public VectorMovie(IEnumerable<VectorSymbol> symbols, int maxPreparedMorphSamples)
        : this(symbols, maxPreparedMorphSamples, DefaultMaximumPreparedGlyphRuns)
    {
    }

    /// <summary>
    /// Creates a movie with explicit limits for prepared path/stroke samples and individually animated glyph runs.
    /// </summary>
    public VectorMovie(IEnumerable<VectorSymbol> symbols, int maxPreparedMorphSamples, int maxPreparedGlyphRuns)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        ArgumentOutOfRangeException.ThrowIfNegative(maxPreparedMorphSamples);
        ArgumentOutOfRangeException.ThrowIfNegative(maxPreparedGlyphRuns);
        _symbols = new Dictionary<string, VectorSymbol>(StringComparer.Ordinal);
        foreach (VectorSymbol symbol in symbols)
        {
            ArgumentNullException.ThrowIfNull(symbol);
            if (!_symbols.TryAdd(symbol.Name, symbol))
            {
                throw new ArgumentException($"Duplicate symbol '{symbol.Name}'.", nameof(symbols));
            }
        }

        if (_symbols.Count == 0)
        {
            throw new ArgumentException("A movie needs at least one symbol.", nameof(symbols));
        }

        HashSet<VectorSymbol> allSymbols = ValidateGraph();
        foreach (VectorSymbol symbol in allSymbols)
        {
            ValidateTracks(symbol);
        }

        long requiredPathSamples = CountPreparedPathSamples(allSymbols);
        long requiredStrokeSamples = CountPreparedStrokeStyles(allSymbols);
        long requiredPathAndStrokeSamples = requiredPathSamples + requiredStrokeSamples;
        if (requiredPathAndStrokeSamples > maxPreparedMorphSamples)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPreparedMorphSamples),
                $"Movie needs {requiredPathAndStrokeSamples} prepared path/stroke samples, exceeding the limit of {maxPreparedMorphSamples}.");
        }

        long requiredGlyphRuns = CountPreparedGlyphRuns(allSymbols);
        if (requiredGlyphRuns > maxPreparedGlyphRuns)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPreparedGlyphRuns),
                $"Movie needs {requiredGlyphRuns} prepared glyph runs, exceeding the limit of {maxPreparedGlyphRuns}.");
        }

        _preparedPathSamples = PreparePathSamples(allSymbols);
        _preparedStrokeStyles = PrepareStrokeStyles(allSymbols);
        _preparedGlyphRuns = PrepareGlyphRuns(allSymbols);

        foreach (VectorSymbol symbol in allSymbols)
        {
            symbol.Publish();
        }

        _symbolView = new System.Collections.ObjectModel.ReadOnlyDictionary<string, VectorSymbol>(_symbols);
    }

    /// <summary>Published top-level symbols keyed by ordinal name.</summary>
    public IReadOnlyDictionary<string, VectorSymbol> Symbols => _symbolView;

    /// <summary>Resolves a symbol by name.</summary>
    public VectorSymbol GetSymbol(string name) =>
        _symbols.TryGetValue(name, out VectorSymbol? symbol)
            ? symbol!
            : throw new KeyNotFoundException($"Unknown vector symbol '{name}'.");

    /// <summary>Draws a symbol at arbitrary time; scrubbing has no scripting side effects.</summary>
    public void Draw(string symbolName, IDrawingCanvas canvas, float timeSeconds, Vector2 cameraOffset = default, VectorRigPose? rig = null)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        if (!float.IsFinite(timeSeconds) || timeSeconds < 0 ||
            !float.IsFinite(cameraOffset.X) || !float.IsFinite(cameraOffset.Y))
        {
            throw new ArgumentOutOfRangeException(nameof(timeSeconds), "Time and camera offset must be finite and time must be non-negative.");
        }

        DrawSymbol(GetSymbol(symbolName), canvas, timeSeconds, cameraOffset, rig, 0);
    }

    /// <summary>Dispatches scripts crossed by a forward interval (previousTime, currentTime].</summary>
    public void DispatchScripts(string symbolName, float previousTime, float currentTime, object? userState = null)
    {
        if (!float.IsFinite(previousTime) || !float.IsFinite(currentTime) || previousTime < 0 || currentTime < previousTime)
        {
            throw new ArgumentOutOfRangeException(nameof(currentTime), "Script dispatch requires a finite forward interval.");
        }

        DispatchScriptsCore(GetSymbol(symbolName), previousTime, currentTime, userState, 0);
    }

    private static void DispatchScriptsCore(VectorSymbol symbol, float previousTime, float currentTime, object? userState, int depth)
    {
        if (depth > 64)
        {
            throw new InvalidOperationException("Vector symbol nesting exceeded the validated depth.");
        }

        int first = Math.Max(0, (int)MathF.Floor(previousTime * symbol.FramesPerSecond) + 1);
        int last = Math.Min(symbol.FrameCount - 1, (int)MathF.Floor(currentTime * symbol.FramesPerSecond));
        for (int frame = first; frame <= last; frame++)
        {
            if (symbol.TryGetScript(frame, out Action<VectorScriptContext>? script) && script is not null)
            {
                script(new VectorScriptContext(symbol, frame, (float)frame / symbol.FramesPerSecond, userState));
            }
        }

        for (int i = 0; i < symbol.Elements.Count; i++)
        {
            object element = symbol.Elements[i];
            if (element is VectorSymbolInstance instance)
            {
                float childPrevious = ChildTime(symbol, instance, previousTime);
                float childCurrent = ChildTime(symbol, instance, currentTime);
                DispatchScriptsCore(instance.Symbol, childPrevious, childCurrent, userState, depth + 1);
            }
        }
    }

    private void DrawSymbol(VectorSymbol symbol, IDrawingCanvas canvas, float time, Vector2 cameraOffset, VectorRigPose? rig, int depth)
    {
        if (depth > 64)
        {
            throw new InvalidOperationException("Vector symbol nesting exceeded the validated depth.");
        }

        for (int i = 0; i < symbol.Elements.Count; i++)
        {
            object element = symbol.Elements[i];
            switch (element)
            {
                case VectorPathElement path:
                    DrawPath(symbol, path, FindTransform(symbol, path.Transform, path.Name, path.Bone, time, rig),
                        canvas, time, cameraOffset);
                    break;
                case VectorTextElement text:
                    DrawText(symbol, text, FindTransform(symbol, text.Transform, text.Name, text.Bone, time, rig),
                        canvas, time, cameraOffset);
                    break;
                case VectorSymbolInstance instance:
                    {
                        VectorTransform2D transform = FindTransform(symbol, instance.Transform, instance.Name, instance.Bone, time, rig);
                        canvas.Save();
                        try
                        {
                            ApplyTransform(canvas, transform, instance.ParallaxDepth, cameraOffset);
                            if (instance.ClipRect is DrawingRect clipRect)
                            {
                                canvas.ClipRect(clipRect);
                            }
                            if (instance.ClipPath is not null)
                            {
                                canvas.ClipPath(instance.ClipPath);
                            }

                            DrawSymbol(instance.Symbol, canvas, ChildTime(symbol, instance, time), cameraOffset, rig, depth + 1);
                        }
                        finally
                        {
                            canvas.Restore();
                        }
                        break;
                    }
            }
        }
    }

    private void DrawPath(VectorSymbol symbol, VectorPathElement element, VectorTransform2D transform,
        IDrawingCanvas canvas, float time, Vector2 cameraOffset)
    {
        canvas.Save();
        try
        {
            canvas.Opacity *= Math.Clamp(transform.Opacity, 0, 1);
            Matrix3x2 elementMatrix = CreateTransformMatrix(transform, element.ParallaxDepth, cameraOffset);
            if (element.PreparedMatrix is Matrix3x2 preparedMatrix)
            {
                elementMatrix *= preparedMatrix;
            }

            canvas.Transform(elementMatrix);
            DrawingPath path = element.Path;
            if (element.Morph is not null || element.TrimTrack is not null)
            {
                if (!_preparedPathSamples.TryGetValue((symbol, element), out DrawingPath[]? samples))
                {
                    throw new InvalidOperationException("The animated vector path was not prepared for this movie.");
                }

                int frame = FrameIndex(symbol, time);
                path = samples[frame];
            }

            canvas.FillPath(path, element.Fill);
            if (element.Stroke is not null)
            {
                DrawingStrokeStyle style = element.StrokeStyle;
                if (element.DashOffsetTrack is not null)
                {
                    if (!_preparedStrokeStyles.TryGetValue((symbol, element), out DrawingStrokeStyle[]? styles))
                    {
                        throw new InvalidOperationException("The animated vector stroke was not prepared for this movie.");
                    }

                    style = styles[FrameIndex(symbol, time)];
                }

                canvas.StrokePath(path, element.Stroke, style);
            }
        }
        finally
        {
            canvas.Restore();
        }
    }

    private void DrawText(VectorSymbol symbol, VectorTextElement element, VectorTransform2D transform,
        IDrawingCanvas canvas, float time, Vector2 cameraOffset)
    {
        if (element.GlyphTracks.Count == 0)
        {
            canvas.Save();
            try
            {
                ApplyTransform(canvas, transform, element.ParallaxDepth, cameraOffset);
                canvas.DrawGlyphRun(element.Glyphs, Vector2.Zero, element.Paint);
            }
            finally
            {
                canvas.Restore();
            }

            return;
        }

        PreparedGlyphRuns prepared = _preparedGlyphRuns[(symbol, element)];
        Matrix3x2 elementMatrix = CreateTransformMatrix(transform, element.ParallaxDepth, cameraOffset);
        ReadOnlySpan<DrawingPositionedGlyph> sourceGlyphs = element.Glyphs.Glyphs.Span;
        for (int i = 0; i < prepared.Runs.Length; i++)
        {
            VectorTransform2D glyphTransform = prepared.Tracks[i]?.Sample(time) ?? VectorTransform2D.Identity;
            Vector2 glyphPosition = sourceGlyphs[i].Position;
            Matrix3x2 aroundGlyphOrigin =
                Matrix3x2.CreateTranslation(-glyphPosition) *
                glyphTransform.ToMatrix() *
                Matrix3x2.CreateTranslation(glyphPosition);
            canvas.Save();
            try
            {
                canvas.Opacity *= Math.Clamp(transform.Opacity * glyphTransform.Opacity, 0, 1);
                canvas.Transform(aroundGlyphOrigin * elementMatrix);
                canvas.DrawGlyphRun(prepared.Runs[i], Vector2.Zero, element.Paint);
            }
            finally
            {
                canvas.Restore();
            }
        }
    }

    private static void ApplyTransform(IDrawingCanvas canvas, VectorTransform2D transform, float depth, Vector2 cameraOffset)
    {
        canvas.Opacity *= Math.Clamp(transform.Opacity, 0, 1);
        canvas.Transform(CreateTransformMatrix(transform, depth, cameraOffset));
    }

    private static Matrix3x2 CreateTransformMatrix(VectorTransform2D transform, float depth, Vector2 cameraOffset)
    {
        Vector2 position = transform.Position - cameraOffset * depth;
        return Matrix3x2.CreateScale(transform.Scale) * Matrix3x2.CreateRotation(transform.Rotation) *
            Matrix3x2.CreateTranslation(position);
    }

    private static VectorTransform2D FindTransform(VectorSymbol symbol, VectorTransform2D authored, string? name, string? bone, float time, VectorRigPose? rig)
    {
        VectorTransform2D value = authored;
        if (name is not null)
        {
            for (int i = 0; i < symbol.Tracks.Count; i++)
            {
                VectorTransformTrack track = symbol.Tracks[i];
                if (string.Equals(track.TargetName, name, StringComparison.Ordinal))
                {
                    VectorTransform2D animated = track.Sample(time);
                    value = new(authored.Position + animated.Position, authored.Rotation + animated.Rotation,
                        authored.Scale * animated.Scale, authored.Opacity * animated.Opacity);
                }
            }
        }

        if (bone is not null && rig is not null && rig.TryGetTransform(bone, out VectorTransform2D boneTransform))
        {
            value = new(Vector2.Transform(value.Position, boneTransform.ToMatrix()),
                value.Rotation + boneTransform.Rotation, value.Scale * boneTransform.Scale,
                value.Opacity * boneTransform.Opacity);
        }

        return value;
    }

    private HashSet<VectorSymbol> ValidateGraph()
    {
        Dictionary<VectorSymbol, byte> marks = new(ReferenceEqualityComparer.Instance);
        HashSet<VectorSymbol> allSymbols = new(ReferenceEqualityComparer.Instance);
        foreach (VectorSymbol symbol in _symbols.Values)
        {
            Visit(symbol, marks, allSymbols, 0);
        }

        return allSymbols;

        static void Visit(VectorSymbol symbol, Dictionary<VectorSymbol, byte> marks, HashSet<VectorSymbol> allSymbols, int depth)
        {
            if (depth > 64)
            {
                throw new ArgumentException("Vector symbol nesting exceeds 64 levels.");
            }

            allSymbols.Add(symbol);
            if (marks.TryGetValue(symbol, out byte mark))
            {
                if (mark == 1)
                {
                    throw new ArgumentException($"Cyclic vector symbol reference at '{symbol.Name}'.");
                }

                return;
            }

            marks[symbol] = 1;
            for (int i = 0; i < symbol.Elements.Count; i++)
            {
                object element = symbol.Elements[i];
                if (element is VectorSymbolInstance instance)
                {
                    Visit(instance.Symbol, marks, allSymbols, depth + 1);
                }

                switch (element)
                {
                    case VectorPathElement path:
                        ValidateElement(path.Transform, path.ParallaxDepth, path.Name, symbol.Name);
                        if (path.Morph is not null &&
                            (!float.IsFinite(path.Morph.StartTime) || !float.IsFinite(path.Morph.EndTime)))
                        {
                            throw new ArgumentException($"Path '{path.Name ?? "<unnamed>"}' has invalid morph timing.");
                        }
                        if (path.DashOffsetTrack is not null &&
                            (path.Stroke is null || path.StrokeStyle.DashPattern.IsEmpty))
                        {
                            throw new ArgumentException($"Path '{path.Name ?? "<unnamed>"}' needs a dashed stroke to animate its dash offset.");
                        }
                        break;
                    case VectorTextElement text:
                        ValidateElement(text.Transform, text.ParallaxDepth, text.Name, symbol.Name);
                        ValidateGlyphTracks(text, symbol.Name);
                        break;
                    case VectorSymbolInstance nested:
                        ValidateElement(nested.Transform, nested.ParallaxDepth, nested.Name, symbol.Name);
                        if (!float.IsFinite(nested.PlaybackSpeed) || nested.PlaybackSpeed <= 0 ||
                            !float.IsFinite(nested.TimeOffsetSeconds) || !Enum.IsDefined(nested.PlaybackMode))
                        {
                            throw new ArgumentException($"Nested instance '{nested.Name ?? "<unnamed>"}' has invalid playback settings.");
                        }
                        break;
                }
            }

            marks[symbol] = 2;
        }
    }

    private static void ValidateTracks(VectorSymbol symbol)
    {
        foreach (VectorTransformTrack track in symbol.Tracks)
        {
            bool found = false;
            foreach (object element in symbol.Elements)
            {
                string? name = element switch
                {
                    VectorPathElement path => path.Name,
                    VectorTextElement text => text.Name,
                    VectorSymbolInstance instance => instance.Name,
                    _ => null
                };
                if (string.Equals(name, track.TargetName, StringComparison.Ordinal))
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                throw new ArgumentException($"Animation target '{track.TargetName}' does not exist in symbol '{symbol.Name}'.");
            }
        }
    }

    private static void ValidateGlyphTracks(VectorTextElement element, string symbolName)
    {
        int glyphCount = element.Glyphs.Glyphs.Length;
        for (int i = 0; i < element.GlyphTracks.Count; i++)
        {
            VectorGlyphTransformTrack track = element.GlyphTracks[i];
            if (track.GlyphIndex >= glyphCount)
            {
                throw new ArgumentException(
                    $"Text element '{element.Name ?? "<unnamed>"}' in symbol '{symbolName}' has a glyph track outside its shaped run.");
            }

            for (int j = 0; j < i; j++)
            {
                if (element.GlyphTracks[j].GlyphIndex == track.GlyphIndex)
                {
                    throw new ArgumentException(
                        $"Text element '{element.Name ?? "<unnamed>"}' in symbol '{symbolName}' has duplicate tracks for glyph {track.GlyphIndex}.");
                }
            }
        }
    }

    private static long CountPreparedPathSamples(IEnumerable<VectorSymbol> symbols)
    {
        long count = 0;
        foreach (VectorSymbol symbol in symbols)
        {
            for (int i = 0; i < symbol.Elements.Count; i++)
            {
                if (symbol.Elements[i] is VectorPathElement { } path &&
                    (path.Morph is not null || path.TrimTrack is not null))
                {
                    count += symbol.FrameCount;
                }
            }
        }

        return count;
    }

    private static long CountPreparedStrokeStyles(IEnumerable<VectorSymbol> symbols)
    {
        long count = 0;
        foreach (VectorSymbol symbol in symbols)
        {
            for (int i = 0; i < symbol.Elements.Count; i++)
            {
                if (symbol.Elements[i] is VectorPathElement { DashOffsetTrack: not null })
                {
                    count += symbol.FrameCount;
                }
            }
        }

        return count;
    }

    private static long CountPreparedGlyphRuns(IEnumerable<VectorSymbol> symbols)
    {
        long count = 0;
        foreach (VectorSymbol symbol in symbols)
        {
            for (int i = 0; i < symbol.Elements.Count; i++)
            {
                if (symbol.Elements[i] is VectorTextElement { GlyphTracks.Count: > 0 } text)
                {
                    count += text.Glyphs.Glyphs.Length;
                }
            }
        }

        return count;
    }

    private static Dictionary<(VectorSymbol Symbol, VectorPathElement Element), DrawingPath[]> PreparePathSamples(
        IEnumerable<VectorSymbol> symbols)
    {
        Dictionary<(VectorSymbol Symbol, VectorPathElement Element), DrawingPath[]> prepared = [];
        foreach (VectorSymbol symbol in symbols)
        {
            for (int i = 0; i < symbol.Elements.Count; i++)
            {
                if (symbol.Elements[i] is not VectorPathElement path ||
                    path.Morph is null && path.TrimTrack is null ||
                    prepared.ContainsKey((symbol, path)))
                {
                    continue;
                }

                DrawingPath[] samples = new DrawingPath[symbol.FrameCount];
                for (int frame = 0; frame < samples.Length; frame++)
                {
                    float time = frame / (float)symbol.FramesPerSecond;
                    DrawingPath sample = path.Morph?.Sample(time) ?? path.Path;
                    if (path.TrimTrack is not null)
                    {
                        VectorPathTrimParameters trim = path.TrimTrack.Sample(time);
                        sample = VectorPathTrim.Apply(sample, trim.Start, trim.End, trim.Offset);
                    }

                    samples[frame] = sample;
                }

                prepared.Add((symbol, path), samples);
            }
        }

        return prepared;
    }

    private static Dictionary<(VectorSymbol Symbol, VectorPathElement Element), DrawingStrokeStyle[]> PrepareStrokeStyles(
        IEnumerable<VectorSymbol> symbols)
    {
        Dictionary<(VectorSymbol Symbol, VectorPathElement Element), DrawingStrokeStyle[]> prepared = [];
        foreach (VectorSymbol symbol in symbols)
        {
            for (int i = 0; i < symbol.Elements.Count; i++)
            {
                if (symbol.Elements[i] is not VectorPathElement { DashOffsetTrack: not null } path ||
                    prepared.ContainsKey((symbol, path)))
                {
                    continue;
                }

                DrawingStrokeStyle style = path.StrokeStyle;
                DrawingStrokeStyle[] samples = new DrawingStrokeStyle[symbol.FrameCount];
                for (int frame = 0; frame < samples.Length; frame++)
                {
                    float time = frame / (float)symbol.FramesPerSecond;
                    samples[frame] = new DrawingStrokeStyle(style.Width, style.LineCap, style.LineJoin,
                        style.MiterLimit, style.DashPattern.Span, path.DashOffsetTrack!.Sample(time));
                }

                prepared.Add((symbol, path), samples);
            }
        }

        return prepared;
    }

    private static Dictionary<(VectorSymbol Symbol, VectorTextElement Element), PreparedGlyphRuns> PrepareGlyphRuns(
        IEnumerable<VectorSymbol> symbols)
    {
        Dictionary<(VectorSymbol Symbol, VectorTextElement Element), PreparedGlyphRuns> prepared = [];
        foreach (VectorSymbol symbol in symbols)
        {
            for (int i = 0; i < symbol.Elements.Count; i++)
            {
                if (symbol.Elements[i] is not VectorTextElement { GlyphTracks.Count: > 0 } text ||
                    prepared.ContainsKey((symbol, text)))
                {
                    continue;
                }

                ReadOnlySpan<DrawingPositionedGlyph> glyphs = text.Glyphs.Glyphs.Span;
                DrawingGlyphRun[] runs = new DrawingGlyphRun[glyphs.Length];
                VectorGlyphTransformTrack?[] tracks = new VectorGlyphTransformTrack?[glyphs.Length];
                for (int glyph = 0; glyph < glyphs.Length; glyph++)
                {
                    runs[glyph] = CreateSingleGlyphRun(text.Glyphs, glyphs[glyph]);
                }

                for (int track = 0; track < text.GlyphTracks.Count; track++)
                {
                    VectorGlyphTransformTrack glyphTrack = text.GlyphTracks[track];
                    tracks[glyphTrack.GlyphIndex] = glyphTrack;
                }

                prepared.Add((symbol, text), new PreparedGlyphRuns(runs, tracks));
            }
        }

        return prepared;
    }

    private static DrawingGlyphRun CreateSingleGlyphRun(DrawingGlyphRun source, DrawingPositionedGlyph glyph)
    {
        Span<DrawingPositionedGlyph> singleGlyph = stackalloc DrawingPositionedGlyph[1];
        singleGlyph[0] = glyph;
        return new DrawingGlyphRun(source.FontFace, source.FontSize, singleGlyph);
    }

    private static int FrameIndex(VectorSymbol symbol, float time)
    {
        float framePosition = time * symbol.FramesPerSecond;
        if (framePosition <= 0)
        {
            return 0;
        }

        int lastFrame = symbol.FrameCount - 1;
        if (framePosition >= lastFrame)
        {
            return lastFrame;
        }

        return (int)framePosition;
    }

    private static void ValidateElement(VectorTransform2D transform, float depth, string? elementName, string symbolName)
    {
        if (!VectorTransformTrack.IsFinite(transform) || !float.IsFinite(depth))
        {
            throw new ArgumentException($"Element '{elementName ?? "<unnamed>"}' in symbol '{symbolName}' has invalid transform/parallax data.");
        }
    }

    private static float ChildTime(VectorSymbol parent, VectorSymbolInstance instance, float parentTime)
    {
        float time;
        if (instance.PlaybackMode == VectorNestedPlaybackMode.Synchronized)
        {
            float parentDuration = parent.FrameCount / (float)parent.FramesPerSecond;
            float childDuration = instance.Symbol.FrameCount / (float)instance.Symbol.FramesPerSecond;
            float progress = parentDuration <= 0 ? 0 : Math.Clamp(parentTime / parentDuration, 0, 1);
            time = progress * childDuration;
        }
        else
        {
            time = parentTime * instance.PlaybackSpeed;
        }

        return Math.Max(0, time + instance.TimeOffsetSeconds);
    }

    private readonly record struct PreparedGlyphRuns(DrawingGlyphRun[] Runs, VectorGlyphTransformTrack?[] Tracks);
}
