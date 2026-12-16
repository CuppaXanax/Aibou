using System.Numerics;
using Aibou.Drawing;

namespace Aibou.Animation.Vector;

/// <summary>Validated vector-symbol composition with deterministic drawing and C# frame events.</summary>
public sealed class VectorMovie
{
    private const int DefaultMaximumPreparedMorphSamples = 16_384;
    private readonly Dictionary<string, VectorSymbol> _symbols;
    private readonly Dictionary<(VectorSymbol Symbol, VectorPathElement Element), DrawingPath[]> _preparedMorphSamples;
    private readonly IReadOnlyDictionary<string, VectorSymbol> _symbolView;

    /// <summary>Creates a movie, validates nested-symbol cycles and animation bindings, then publishes its symbols.</summary>
    public VectorMovie(IEnumerable<VectorSymbol> symbols)
        : this(symbols, DefaultMaximumPreparedMorphSamples)
    {
    }

    /// <summary>
    /// Creates a movie and prepares frame-quantized path morphs, rejecting aggregate sample counts above the supplied limit.
    /// </summary>
    public VectorMovie(IEnumerable<VectorSymbol> symbols, int maxPreparedMorphSamples)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        ArgumentOutOfRangeException.ThrowIfNegative(maxPreparedMorphSamples);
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

        long requiredMorphSamples = CountPreparedMorphSamples(allSymbols);
        if (requiredMorphSamples > maxPreparedMorphSamples)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPreparedMorphSamples),
                $"Movie needs {requiredMorphSamples} prepared morph samples, exceeding the limit of {maxPreparedMorphSamples}.");
        }

        _preparedMorphSamples = PrepareMorphSamples(allSymbols);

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
                    DrawText(text, FindTransform(symbol, text.Transform, text.Name, text.Bone, time, rig), canvas, cameraOffset);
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
            ApplyTransform(canvas, transform, element.ParallaxDepth, cameraOffset);
            DrawingPath path = element.Path;
            if (element.Morph is not null)
            {
                if (!_preparedMorphSamples.TryGetValue((symbol, element), out DrawingPath[]? samples))
                {
                    throw new InvalidOperationException("The vector path morph was not prepared for this movie.");
                }

                int frame = FrameIndex(symbol, time);
                path = samples[frame];
            }

            canvas.FillPath(path, element.Fill);
            if (element.Stroke is not null)
            {
                canvas.StrokePath(path, element.Stroke, element.StrokeStyle);
            }
        }
        finally
        {
            canvas.Restore();
        }
    }

    private static void DrawText(VectorTextElement element, VectorTransform2D transform, IDrawingCanvas canvas, Vector2 cameraOffset)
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
    }

    private static void ApplyTransform(IDrawingCanvas canvas, VectorTransform2D transform, float depth, Vector2 cameraOffset)
    {
        canvas.Opacity *= Math.Clamp(transform.Opacity, 0, 1);
        Vector2 position = transform.Position - cameraOffset * depth;
        canvas.Transform(Matrix3x2.CreateScale(transform.Scale) * Matrix3x2.CreateRotation(transform.Rotation) * Matrix3x2.CreateTranslation(position));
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
                        break;
                    case VectorTextElement text:
                        ValidateElement(text.Transform, text.ParallaxDepth, text.Name, symbol.Name);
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

    private static long CountPreparedMorphSamples(IEnumerable<VectorSymbol> symbols)
    {
        long count = 0;
        foreach (VectorSymbol symbol in symbols)
        {
            for (int i = 0; i < symbol.Elements.Count; i++)
            {
                if (symbol.Elements[i] is VectorPathElement { Morph: not null })
                {
                    count += symbol.FrameCount;
                }
            }
        }

        return count;
    }

    private static Dictionary<(VectorSymbol Symbol, VectorPathElement Element), DrawingPath[]> PrepareMorphSamples(
        IEnumerable<VectorSymbol> symbols)
    {
        Dictionary<(VectorSymbol Symbol, VectorPathElement Element), DrawingPath[]> prepared = [];
        foreach (VectorSymbol symbol in symbols)
        {
            for (int i = 0; i < symbol.Elements.Count; i++)
            {
                if (symbol.Elements[i] is not VectorPathElement { Morph: not null } path ||
                    prepared.ContainsKey((symbol, path)))
                {
                    continue;
                }

                DrawingPath[] samples = new DrawingPath[symbol.FrameCount];
                for (int frame = 0; frame < samples.Length; frame++)
                {
                    samples[frame] = path.Morph!.Sample(frame / (float)symbol.FramesPerSecond);
                }

                prepared.Add((symbol, path), samples);
            }
        }

        return prepared;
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
}
