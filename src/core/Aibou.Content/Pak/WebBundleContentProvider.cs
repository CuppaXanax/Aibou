using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Aibou.Content.Pak;

/// <summary>Fetches hash-named web bundles on demand and serves their entries as pak content.</summary>
public sealed class WebBundleContentProvider : IContentProvider, IDisposable
{
    private const string Prefix = "pak://";
    private readonly string _baseUrl;
    private readonly Func<string, CancellationToken, Task<byte[]>> _fetchBundleAsync;
    private readonly Dictionary<string, PakContentPackage> _packageByAsset;
    private readonly ConcurrentDictionary<string, Lazy<Task<AibouPakArchive>>> _archives = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public string Name => "WebBundles";

    /// <summary>Creates a browser content source from the package manifest and a Cache Storage-backed fetch delegate.</summary>
    public WebBundleContentProvider(
        ReadOnlySpan<byte> manifestJson,
        string baseUrl,
        Func<string, CancellationToken, Task<byte[]>> fetchBundleAsync)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseUrl);
        ArgumentNullException.ThrowIfNull(fetchBundleAsync);
        PakContentManifest manifest = PakContentManifest.Deserialize(manifestJson);
        if (manifest.Target != "web")
        {
            throw new InvalidDataException($"Web bundle source requires a web package manifest, not '{manifest.Target}'.");
        }

        _baseUrl = baseUrl.EndsWith('/', StringComparison.Ordinal) ? baseUrl : baseUrl + "/";
        _fetchBundleAsync = fetchBundleAsync;
        var packageByFile = manifest.Packages.ToDictionary(static package => package.FileName, StringComparer.Ordinal);
        _packageByAsset = new Dictionary<string, PakContentPackage>(StringComparer.OrdinalIgnoreCase);
        foreach (PakContentAsset asset in manifest.Assets)
        {
            _packageByAsset.Add(asset.Path, packageByFile[asset.PackageFile]);
        }
    }

    /// <inheritdoc />
    public bool CanHandle(string uri) =>
        TryGetPath(uri, out string path) && _packageByAsset.ContainsKey(path);

    /// <inheritdoc />
    public async Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
    {
        if (!TryGetPath(uri, out string path) || !_packageByAsset.TryGetValue(path, out PakContentPackage? package))
        {
            throw new FileNotFoundException($"Asset '{uri}' is not present in the web bundle manifest.", uri);
        }

        AibouPakArchive archive = await GetArchiveAsync(package, cancellationToken).ConfigureAwait(false);
        return archive.OpenReadStream(path);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (Lazy<Task<AibouPakArchive>> lazy in _archives.Values)
        {
            if (lazy.IsValueCreated && lazy.Value.IsCompletedSuccessfully)
            {
                lazy.Value.Result.Dispose();
            }
        }
    }

    private async Task<AibouPakArchive> GetArchiveAsync(PakContentPackage package, CancellationToken cancellationToken)
    {
        Lazy<Task<AibouPakArchive>> lazy = _archives.GetOrAdd(
            package.FileName,
            _ => new Lazy<Task<AibouPakArchive>>(
                () => LoadArchiveAsync(package, CancellationToken.None),
                LazyThreadSafetyMode.ExecutionAndPublication));
        Task<AibouPakArchive> load = lazy.Value;
        try
        {
            return await load.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            if (load.IsFaulted || load.IsCanceled)
            {
                ((ICollection<KeyValuePair<string, Lazy<Task<AibouPakArchive>>>>)_archives)
                    .Remove(new KeyValuePair<string, Lazy<Task<AibouPakArchive>>>(package.FileName, lazy));
            }

            throw;
        }
    }

    private async Task<AibouPakArchive> LoadArchiveAsync(PakContentPackage package, CancellationToken cancellationToken)
    {
        string url = _baseUrl + package.FileName;
        byte[] bytes = await _fetchBundleAsync(url, cancellationToken).ConfigureAwait(false);
        string actualHash = Convert.ToHexString(SHA256.HashData(bytes));
        if (!actualHash.Equals(package.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Web content bundle '{package.FileName}' failed SHA-256 verification; verify the deployed bundle matches manifest.json.");
        }

        return AibouPakArchive.Open(new MemoryStream(bytes, writable: false));
    }

    private static bool TryGetPath(string uri, out string path)
    {
        if (uri.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            path = uri[Prefix.Length..];
            return true;
        }

        path = uri;
        return false;
    }
}
