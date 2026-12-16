using System.Numerics;
using Aibou.Drawing;

namespace Aibou.Animation.Vector;


/// <summary>Named symbol whose display list can contain vector paths, text, and nested symbols.</summary>
public sealed class VectorSymbol
{
    private readonly List<object> _elements = [];
    private readonly List<VectorTransformTrack> _tracks = [];
    private readonly SortedDictionary<int, Action<VectorScriptContext>> _scripts = [];
    private readonly IReadOnlyList<object> _elementView;
    private readonly IReadOnlyList<VectorTransformTrack> _trackView;
    private bool _published;

    /// <summary>Creates a symbol with a positive logical size and frame rate.</summary>
    public VectorSymbol(string name, float width, float height, int framesPerSecond = 24, int frameCount = 1)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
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
        Name = name;
        Width = width;
        Height = height;
        FramesPerSecond = framesPerSecond;
        FrameCount = frameCount;
        _elementView = _elements.AsReadOnly();
        _trackView = _tracks.AsReadOnly();
    }

    /// <summary>Symbol identifier.</summary>
    public string Name { get; }
    /// <summary>Logical width.</summary>
    public float Width { get; }
    /// <summary>Logical height.</summary>
    public float Height { get; }
    /// <summary>Authored frame rate.</summary>
    public int FramesPerSecond { get; }
    /// <summary>Number of frames in this symbol timeline.</summary>
    public int FrameCount { get; }
    /// <summary>Read-only display-list elements.</summary>
    public IReadOnlyList<object> Elements => _elementView;
    /// <summary>Read-only transform animation tracks.</summary>
    public IReadOnlyList<VectorTransformTrack> Tracks => _trackView;

    /// <summary>Adds an immutable path element before publishing the movie.</summary>
    public VectorSymbol Add(VectorPathElement element)
    {
        EnsureEditable();
        _elements.Add(element ?? throw new ArgumentNullException(nameof(element)));
        return this;
    }
    /// <summary>Adds a shaped text element before publishing the movie.</summary>
    public VectorSymbol Add(VectorTextElement element)
    {
        EnsureEditable();
        _elements.Add(element ?? throw new ArgumentNullException(nameof(element)));
        return this;
    }
    /// <summary>Adds a nested symbol instance before publishing the movie.</summary>
    public VectorSymbol Add(VectorSymbolInstance element)
    {
        EnsureEditable();
        _elements.Add(element ?? throw new ArgumentNullException(nameof(element)));
        return this;
    }
    /// <summary>Adds an animation track before publishing the movie.</summary>
    public VectorSymbol Animate(VectorTransformTrack track)
    {
        EnsureEditable();
        _tracks.Add(track ?? throw new ArgumentNullException(nameof(track)));
        return this;
    }
    /// <summary>Registers a C# frame script. Scripts run only when forward playback crosses their frame.</summary>
    public VectorSymbol OnFrame(int frame, Action<VectorScriptContext> script)
    {
        EnsureEditable();
        ArgumentOutOfRangeException.ThrowIfNegative(frame);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(frame, FrameCount);
        _scripts[frame] = script ?? throw new ArgumentNullException(nameof(script));
        return this;
    }

    internal bool TryGetScript(int frame, out Action<VectorScriptContext>? script) => _scripts.TryGetValue(frame, out script);
    internal void Publish() => _published = true;
    private void EnsureEditable()
    {
        if (_published)
        {
            throw new InvalidOperationException("A published vector symbol is immutable.");
        }
    }
}

