namespace Aibou.Content.Pak;

/// <summary>
/// Serves assets from a mounted <see cref="AibouPakArchive"/> for URIs using the <c>pak://</c> scheme.
/// </summary>
public sealed class PakContentProvider : IContentProvider, IDisposable
{
    private const string Prefix = "pak://";
    private readonly AibouPakArchive _archive;

    /// <summary>Gets the name.</summary>
    public string Name => "AibouPak";

    /// <summary>Initializes a new instance of <see cref="PakContentProvider"/>.</summary>
    public PakContentProvider(AibouPakArchive archive)
    {
        _archive = archive;
    }

    /// <summary>Performs the can handle operation.</summary>
    public bool CanHandle(string uri)
    {
        if (!uri.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return false;
        return _archive.Contains(uri[Prefix.Length..]);
    }

    /// <summary>Performs the open read async operation.</summary>
    public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
    {
        string relative = uri.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
            ? uri[Prefix.Length..]
            : uri;
        return Task.FromResult(_archive.OpenReadStream(relative));
    }

    /// <summary>Releases all resources used by this instance.</summary>
    public void Dispose() => _archive.Dispose();
}
