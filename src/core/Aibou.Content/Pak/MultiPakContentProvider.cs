using Aibou.Core.Diagnostics;

namespace Aibou.Content.Pak;

/// <summary>Serves content from a deterministic set of mounted pak archives.</summary>
[MustDispose]
public sealed class MultiPakContentProvider : IContentProvider, ILevelContentSource, IDisposable
{
    private const string Prefix = "pak://";
    private readonly Dictionary<string, AibouPakArchive> _archivesByPath;
    private readonly AibouPakArchive[] _archives;

    /// <inheritdoc />
    public string Name => "MultiPak";

    /// <summary>Opens every pak referenced by the package manifest in the specified directory.</summary>
    public MultiPakContentProvider(string packageDirectory, PakCodecRegistry? codecs = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packageDirectory);
        string root = Path.GetFullPath(packageDirectory);
        string rootPrefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        string manifestPath = Path.Combine(root, "manifest.json");
        PakContentManifest manifest = PakContentManifest.Deserialize(File.ReadAllBytes(manifestPath));
        if (manifest.Target == "web")
        {
            throw new InvalidDataException("Multi-pak content source cannot open a web package manifest.");
        }

        _archivesByPath = new Dictionary<string, AibouPakArchive>(StringComparer.OrdinalIgnoreCase);
        var expectedPackageByAsset = manifest.Assets.ToDictionary(
            static asset => asset.Path,
            static asset => asset.PackageFile,
            StringComparer.OrdinalIgnoreCase);
        var opened = new List<AibouPakArchive>(manifest.Packages.Length);
        try
        {
            foreach (PakContentPackage package in manifest.Packages)
            {
                string path = Path.GetFullPath(Path.Combine(root, package.FileName.Replace('/', Path.DirectorySeparatorChar)));
                if (!path.StartsWith(rootPrefix, OperatingSystem.IsWindows()
                        ? StringComparison.OrdinalIgnoreCase
                        : StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"Package file '{package.FileName}' resolves outside '{root}'.");
                }

                AibouPakArchive archive = AibouPakArchive.OpenFile(path, codecs);
                TrackArchive(opened, archive);
                foreach (string contentPath in archive.Paths)
                {
                    if (!expectedPackageByAsset.TryGetValue(contentPath, out string? expectedPackage) ||
                        !expectedPackage.Equals(package.FileName, StringComparison.Ordinal))
                    {
                        throw new InvalidDataException($"Pak file '{package.FileName}' contains unlisted asset '{contentPath}'.");
                    }

                    if (!_archivesByPath.TryAdd(contentPath, archive))
                    {
                        throw new InvalidDataException($"Asset '{contentPath}' occurs in more than one pak file.");
                    }
                }
            }

            if (_archivesByPath.Count != expectedPackageByAsset.Count)
            {
                string missingPath = expectedPackageByAsset.Keys.First(path => !_archivesByPath.ContainsKey(path));
                throw new InvalidDataException($"Package manifest asset '{missingPath}' is missing from its pak file.");
            }

            _archives = [.. opened];
        }
        catch
        {
            foreach (AibouPakArchive archive in opened)
            {
                archive.Dispose();
            }

            throw;
        }
    }

    /// <inheritdoc />
    public bool CanHandle(string uri) =>
        TryGetPath(uri, out string path) && _archivesByPath.ContainsKey(path);

    /// <inheritdoc />
    public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryGetPath(uri, out string path) || !_archivesByPath.TryGetValue(path, out AibouPakArchive? archive))
        {
            throw new FileNotFoundException($"Asset '{uri}' is not present in the mounted pak files.", uri);
        }

        return Task.FromResult(archive.OpenReadStream(path));
    }

    /// <inheritdoc />
    public Task PrefetchLevelAsync(string levelUri, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(levelUri);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void ReleaseLevel(string levelUri) => ArgumentException.ThrowIfNullOrWhiteSpace(levelUri);

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (AibouPakArchive archive in _archives)
        {
            archive.Dispose();
        }
    }

    private static bool TryGetPath(string uri, out string path)
    {
        if (uri.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            uri = uri[Prefix.Length..];
        }

        path = uri.Replace('\\', '/').TrimStart('/');
        if (path.StartsWith("Content/", StringComparison.OrdinalIgnoreCase))
        {
            path = path["Content/".Length..];
        }

        return true;
    }

    private static void TrackArchive(List<AibouPakArchive> archives, [TransfersOwnership] AibouPakArchive archive) =>
        archives.Add(archive);
}
