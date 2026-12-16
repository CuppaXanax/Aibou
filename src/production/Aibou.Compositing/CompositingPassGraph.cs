using System.Collections.ObjectModel;

namespace Aibou.Compositing;

/// <summary>Authored named composition outputs that can be exported independently.</summary>
public sealed class CompositingPassGraph
{
    private readonly List<Pass> _passes = [];
    private readonly List<string> _names = [];
    private readonly ReadOnlyCollection<string> _namesView;

    /// <summary>Creates an empty pass graph.</summary>
    public CompositingPassGraph()
    {
        _namesView = _names.AsReadOnly();
    }

    /// <summary>Names of the registered outputs in authored order.</summary>
    public IReadOnlyList<string> PassNames => _namesView;

    /// <summary>Adds a named output and snapshots its layer descriptors.</summary>
    public CompositingPassGraph AddPass(string name, int width, int height, ReadOnlySpan<CompositingLayer> layers)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (_names.Contains(name, StringComparer.Ordinal))
        {
            throw new InvalidOperationException($"A compositing pass named '{name}' already exists.");
        }

        foreach (CompositingLayer layer in layers)
        {
            if (!layer.TryGetInverse(out _))
            {
                throw new ArgumentException("All layer transforms must be invertible.", nameof(layers));
            }
        }

        _passes.Add(new Pass(name, width, height, layers.ToArray()));
        _names.Add(name);
        return this;
    }

    /// <summary>Composes one named output into caller-owned storage.</summary>
    public void ExportPass(string name, Span<LinearRgba> destination)
    {
        Pass pass = Find(name);
        LinearCompositor.Compose(pass.Layers, destination, pass.Width, pass.Height);
    }

    /// <summary>Composes one named output into a newly allocated pixel array.</summary>
    public LinearRgba[] ExportPass(string name)
    {
        Pass pass = Find(name);
        return LinearCompositor.Compose(pass.Layers, pass.Width, pass.Height);
    }

    private Pass Find(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        for (int i = 0; i < _passes.Count; i++)
        {
            if (string.Equals(_passes[i].Name, name, StringComparison.Ordinal))
            {
                return _passes[i];
            }
        }

        throw new KeyNotFoundException($"No compositing pass named '{name}' is registered.");
    }

    private sealed record Pass(string Name, int Width, int Height, CompositingLayer[] Layers);
}
