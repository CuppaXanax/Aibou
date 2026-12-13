using System.Collections.Concurrent;
using System.Reflection;
using System.Text;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Reads embedded HLSL and WGSL shader sources compiled into the <c>Aibou.Rendering</c> assembly.
/// </summary>
public sealed class EmbeddedShaderSourceProvider : IShaderSourceProvider
{
    private readonly Assembly _assembly;
    private readonly string _resourcePrefix;
    private readonly ConcurrentDictionary<string, string?> _cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Initializes a new <see cref="EmbeddedShaderSourceProvider"/> reading from the specified assembly and resource prefix.
    /// </summary>
    public EmbeddedShaderSourceProvider(Assembly? assembly = null, string resourcePrefix = "Aibou.Rendering.Shaders.")
    {
        _assembly = assembly ?? typeof(EmbeddedShaderSourceProvider).Assembly;
        _resourcePrefix = resourcePrefix;
    }

    /// <inheritdoc />
    public bool TryReadSource(string logicalPath, out string source)
    {
        if (string.IsNullOrWhiteSpace(logicalPath))
        {
            source = string.Empty;
            return false;
        }

        string normalized = NormalizePath(logicalPath);
        string? cached = _cache.GetOrAdd(normalized, LoadResource);
        if (cached is null)
        {
            source = string.Empty;
            return false;
        }

        source = cached;
        return true;
    }

    private string? LoadResource(string normalizedPath)
    {
        string resourceName = _resourcePrefix + normalizedPath.Replace('/', '.');
        using Stream? stream = _assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    internal static string NormalizePath(string logicalPath)
    {
        string p = logicalPath.Trim().Replace('\\', '/');
        while (p.StartsWith("./", StringComparison.Ordinal))
        {
            p = p[2..];
        }
        while (p.StartsWith('/', StringComparison.Ordinal))
        {
            p = p[1..];
        }
        return p;
    }
}
