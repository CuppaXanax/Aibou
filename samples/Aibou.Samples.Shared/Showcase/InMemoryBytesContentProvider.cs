using System.Collections.Concurrent;
using Aibou.Content;

namespace Aibou.Samples.Shared.Showcase;

/// <summary>
/// Platform-neutral in-memory <see cref="IContentProvider"/> for serving fetched or embedded asset bytes (e.g. VRM models in WebAssembly) through <see cref="ContentManager"/>.
/// </summary>
public sealed class InMemoryBytesContentProvider : IContentProvider
{
    private readonly ConcurrentDictionary<string, byte[]> _blobs = new(StringComparer.OrdinalIgnoreCase);

    public string Name => "ShowcaseMemoryProvider";

    public void RegisterBytes(string uri, byte[] bytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(uri);
        ArgumentNullException.ThrowIfNull(bytes);
        _blobs[uri] = bytes;
    }

    public bool Contains(string uri) => _blobs.ContainsKey(uri);

    public bool CanHandle(string uri) => _blobs.ContainsKey(uri);

    public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
    {
        if (_blobs.TryGetValue(uri, out byte[]? data))
        {
            return Task.FromResult<Stream>(new MemoryStream(data, 0, data.Length, writable: false, publiclyVisible: true));
        }

        throw new FileNotFoundException($"In-memory asset '{uri}' was not registered.", uri);
    }
}
