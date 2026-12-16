using System.Collections.Concurrent;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Provides in-memory shader source overrides for custom materials, runtime edits, and unit tests.
/// </summary>
public sealed class InMemoryShaderSourceProvider : IShaderSourceProvider
{
    private readonly ConcurrentDictionary<string, string> _sources = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Registers or replaces the shader source at <paramref name="logicalPath"/>.
    /// </summary>
    public void SetSource(string logicalPath, string source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logicalPath);
        ArgumentNullException.ThrowIfNull(source);
        _sources[EmbeddedShaderSourceProvider.NormalizePath(logicalPath)] = source;
    }

    /// <summary>
    /// Removes a previously registered shader source override.
    /// </summary>
    public bool RemoveSource(string logicalPath)
    {
        if (string.IsNullOrWhiteSpace(logicalPath))
        {
            return false;
        }

        return _sources.TryRemove(EmbeddedShaderSourceProvider.NormalizePath(logicalPath), out _);
    }

    /// <summary>
    /// Clears all registered in-memory shader sources.
    /// </summary>
    public void Clear() => _sources.Clear();

    /// <inheritdoc />
    public bool TryReadSource(string logicalPath, out string source)
    {
        if (string.IsNullOrWhiteSpace(logicalPath))
        {
            source = string.Empty;
            return false;
        }

        return _sources.TryGetValue(EmbeddedShaderSourceProvider.NormalizePath(logicalPath), out source!);
    }
}
