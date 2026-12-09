namespace Aibou.Content.Pak;

/// <summary>
/// Serves assets from a mounted <see cref="AibouPakArchive"/> for URIs using the <c>pak://</c> scheme.
/// </summary>
public sealed class PakContentProvider : IContentProvider, IDisposable
{
    private const string Prefix = "pak://";
    private readonly AibouPakArchive _archive;

    public string Name => "AibouPak";

    public PakContentProvider(AibouPakArchive archive)
    {
        _archive = archive;
    }

    public bool CanHandle(string uri)
    {
        if (!uri.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return false;
        return _archive.Contains(uri[Prefix.Length..]);
    }

    public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
    {
        string relative = uri.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
            ? uri[Prefix.Length..]
            : uri;
        return Task.FromResult(_archive.OpenReadStream(relative));
    }

    public void Dispose() => _archive.Dispose();
}
