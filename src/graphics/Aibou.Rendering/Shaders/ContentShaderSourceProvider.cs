using System.Collections.Concurrent;
using System.Text;
using Aibou.Content;

namespace Aibou.Rendering.Shaders;

/// <summary>
/// Adapts an <see cref="IContentProvider"/> as an <see cref="IShaderSourceProvider"/> for platform-agnostic shader hot reload without direct filesystem dependencies.
/// </summary>
public sealed class ContentShaderSourceProvider : IShaderSourceProvider
{
    private readonly IContentProvider _provider;
    private readonly string _rootPrefix;
    private readonly ConcurrentDictionary<string, string> _cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Initializes a new <see cref="ContentShaderSourceProvider"/> backed by <paramref name="provider"/>.
    /// </summary>
    public ContentShaderSourceProvider(IContentProvider provider, string rootPrefix = "shaders/")
    {
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
        _rootPrefix = string.IsNullOrEmpty(rootPrefix)
            ? string.Empty
            : rootPrefix.Replace('\\', '/').TrimEnd('/') + "/";
    }

    /// <summary>
    /// Preloads or refreshes the specified logical shader paths asynchronously from the underlying <see cref="IContentProvider"/>.
    /// </summary>
    public async ValueTask RefreshAsync(IEnumerable<string> logicalPaths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(logicalPaths);
        foreach (string path in logicalPaths)
        {
            string normalized = EmbeddedShaderSourceProvider.NormalizePath(path);
            string uri = _rootPrefix + normalized;
            if (!_provider.CanHandle(uri))
            {
                _cache.TryRemove(normalized, out _);
                continue;
            }

            try
            {
                await using Stream stream = await _provider.OpenReadAsync(uri, cancellationToken).ConfigureAwait(false);
                using var reader = new StreamReader(stream, Encoding.UTF8);
                _cache[normalized] = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (FileNotFoundException)
            {
                _cache.TryRemove(normalized, out _);
            }
        }
    }

    /// <inheritdoc />
    public bool TryReadSource(string logicalPath, out string source)
    {
        if (string.IsNullOrWhiteSpace(logicalPath))
        {
            source = string.Empty;
            return false;
        }

        return _cache.TryGetValue(EmbeddedShaderSourceProvider.NormalizePath(logicalPath), out source!);
    }

    /// <inheritdoc />
    public async ValueTask<string?> ReadSourceAsync(string logicalPath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(logicalPath))
        {
            return null;
        }

        string normalized = EmbeddedShaderSourceProvider.NormalizePath(logicalPath);
        string uri = _rootPrefix + normalized;
        if (!_provider.CanHandle(uri))
        {
            return null;
        }

        try
        {
            await using Stream stream = await _provider.OpenReadAsync(uri, cancellationToken).ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            string content = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            _cache[normalized] = content;
            return content;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }
}
