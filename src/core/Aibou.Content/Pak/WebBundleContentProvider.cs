using System.Security.Cryptography;
using Aibou.Core.Diagnostics;

namespace Aibou.Content.Pak;

/// <summary>Fetches hash-named web bundles on demand and serves their entries as pak content.</summary>
[MustDispose]
public sealed class WebBundleContentProvider : IContentProvider, ILevelContentSource, IDisposable
{
    private const string Prefix = "pak://";

    private sealed class BundleArchive(PakContentPackage package)
    {
        public PakContentPackage Package { get; } = package;
        public Task? LoadTask { get; set; }
        public AibouPakArchive? Archive { get; set; }
        public int ActiveReaders { get; set; }
        public int LevelReferences { get; set; }
        public bool Retired { get; set; }
    }

    private sealed class LeasedStream([TransfersOwnership] Stream inner, Action release) : Stream
    {
        private Action? _release = release;

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer, cancellationToken);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        public override void Write(ReadOnlySpan<byte> buffer) => inner.Write(buffer);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.WriteAsync(buffer, cancellationToken);
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            inner.WriteAsync(buffer, offset, count, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            try
            {
                if (disposing)
                {
                    inner.Dispose();
                }
            }
            finally
            {
                if (disposing)
                {
                    Interlocked.Exchange(ref _release, null)?.Invoke();
                }

                base.Dispose(disposing);
            }
        }

        public override async ValueTask DisposeAsync()
        {
            try
            {
                await inner.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                try
                {
                    Interlocked.Exchange(ref _release, null)?.Invoke();
                }
                finally
                {
                    await base.DisposeAsync().ConfigureAwait(false);
                    GC.SuppressFinalize(this);
                }
            }
        }
    }

    private readonly object _gate = new();
    private readonly string _baseUrl;
    private readonly Func<string, string, CancellationToken, Task<byte[]>> _fetchBundleAsync;
    private readonly Dictionary<string, PakContentPackage> _packageByAsset;
    private readonly Dictionary<string, PakContentPackage> _packageByFile;
    private readonly Dictionary<string, string[]> _packagesByLevel;
    private readonly Dictionary<string, int> _levelReferences = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, BundleArchive> _archives = new(StringComparer.Ordinal);
    private bool _disposed;

    /// <inheritdoc />
    public string Name => "WebBundles";

    /// <summary>Creates a browser content source from the package manifest and a Cache Storage-backed fetch delegate.</summary>
    public WebBundleContentProvider(
        ReadOnlySpan<byte> manifestJson,
        string baseUrl,
        Func<string, string, CancellationToken, Task<byte[]>> fetchBundleAsync)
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
        _packageByFile = manifest.Packages.ToDictionary(static package => package.FileName, StringComparer.Ordinal);
        _packageByAsset = new Dictionary<string, PakContentPackage>(StringComparer.OrdinalIgnoreCase);
        foreach (PakContentAsset asset in manifest.Assets)
        {
            _packageByAsset.Add(asset.Path, _packageByFile[asset.PackageFile]);
        }

        _packagesByLevel = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (PakContentLevel level in manifest.Levels)
        {
            string key = NormalizeLevelUri(level.LevelUri);
            string[] files = level.PackageFiles.Distinct(StringComparer.Ordinal).ToArray();
            if (_packagesByLevel.TryGetValue(key, out string[]? existing))
            {
                _packagesByLevel[key] = [.. existing, .. files.Except(existing, StringComparer.Ordinal).Order(StringComparer.Ordinal)];
            }
            else
            {
                _packagesByLevel.Add(key, files);
            }
        }
    }

    /// <inheritdoc />
    public bool CanHandle(string uri) =>
        TryGetPath(uri, out string path) && _packageByAsset.ContainsKey(path);

    /// <inheritdoc />
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Aibou",
        "AIBOU024",
        Justification = "The archive remains provider-owned while the returned leased stream holds a read reference.")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Reliability",
        "CA2000",
        Justification = "LeasedStream assumes ownership of the entry stream and releases the archive lease when disposed.")]
    public async Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
    {
        if (!TryGetPath(uri, out string path) || !_packageByAsset.TryGetValue(path, out PakContentPackage? package))
        {
            throw new FileNotFoundException($"Asset '{uri}' is not present in the web bundle manifest.", uri);
        }

        BundleArchive holder;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            holder = GetArchiveLocked(package);
            holder.ActiveReaders++;
        }

        try
        {
            AibouPakArchive archive = await EnsureLoadedAsync(holder, cancellationToken).ConfigureAwait(false);
            Stream content = archive.OpenReadStream(path);
            return new LeasedStream(content, () => ReleaseReader(holder));
        }
        catch
        {
            ReleaseReader(holder);
            throw;
        }
    }

    /// <inheritdoc />
    public async Task PrefetchLevelAsync(string levelUri, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(levelUri);
        string key = NormalizeLevelUri(levelUri);
        BundleArchive[] holders;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_packagesByLevel.TryGetValue(key, out string[]? files))
            {
                throw new FileNotFoundException($"Level '{levelUri}' is not present in the web package manifest.", levelUri);
            }

            _levelReferences.TryGetValue(key, out int references);
            _levelReferences[key] = references + 1;
            holders = new BundleArchive[files.Length];
            for (int i = 0; i < files.Length; i++)
            {
                holders[i] = GetArchiveLocked(_packageByFile[files[i]]);
                if (references == 0)
                {
                    holders[i].LevelReferences++;
                    holders[i].Retired = false;
                }
            }
        }

        try
        {
            await Task.WhenAll(holders.Select(holder => EnsureLoadedAsync(holder, cancellationToken))).ConfigureAwait(false);
        }
        catch
        {
            ReleaseLevel(levelUri);
            throw;
        }
    }

    /// <inheritdoc />
    public void ReleaseLevel(string levelUri)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(levelUri);
        string key = NormalizeLevelUri(levelUri);
        lock (_gate)
        {
            if (!_levelReferences.TryGetValue(key, out int references))
            {
                return;
            }

            if (references > 1)
            {
                _levelReferences[key] = references - 1;
                return;
            }

            _levelReferences.Remove(key);
            foreach (string file in _packagesByLevel[key])
            {
                BundleArchive holder = _archives[file];
                holder.LevelReferences--;
                if (holder.LevelReferences == 0)
                {
                    holder.Retired = true;
                    AibouPakArchive? archive = RetireLocked(file, holder);
                    if (archive is not null)
                    {
                        archive.Dispose();
                    }
                }
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _levelReferences.Clear();
            foreach ((string file, BundleArchive holder) in _archives.ToArray())
            {
                holder.LevelReferences = 0;
                holder.Retired = true;
                AibouPakArchive? archive = RetireLocked(file, holder);
                if (archive is not null)
                {
                    archive.Dispose();
                }
            }
        }
    }

    private BundleArchive GetArchiveLocked(PakContentPackage package)
    {
        if (!_archives.TryGetValue(package.FileName, out BundleArchive? holder))
        {
            holder = new BundleArchive(package);
            _archives.Add(package.FileName, holder);
        }

        holder.Retired = false;
        return holder;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Aibou",
        "AIBOU024",
        Justification = "The archive remains owned by this provider until its level references and read leases are released.")]
    private async Task<AibouPakArchive> EnsureLoadedAsync(BundleArchive holder, CancellationToken cancellationToken)
    {
        Task load;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (holder.Retired && holder.LevelReferences == 0 && holder.ActiveReaders == 0)
            {
                throw new OperationCanceledException("The level bundle reference was released before loading completed.", cancellationToken);
            }

            holder.LoadTask ??= LoadArchiveAsync(holder);
            load = holder.LoadTask;
        }

        await load.WaitAsync(cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            if (holder.Retired && holder.LevelReferences == 0 && holder.ActiveReaders == 0)
            {
                throw new OperationCanceledException("The level bundle reference was released before loading completed.", cancellationToken);
            }

            return holder.Archive
                ?? throw new InvalidDataException($"Web content bundle '{holder.Package.FileName}' did not produce an archive.");
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Reliability",
        "CA2000",
        Justification = "The archive is either disposed immediately or transferred into the provider's bundle holder.")]
    private async Task LoadArchiveAsync(BundleArchive holder)
    {
        PakContentPackage package = holder.Package;
        string url = _baseUrl + package.FileName;
        byte[] bytes = await _fetchBundleAsync(url, package.Sha256, CancellationToken.None).ConfigureAwait(false);
        string actualHash = Convert.ToHexString(SHA256.HashData(bytes));
        if (!actualHash.Equals(package.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Web content bundle '{package.FileName}' failed SHA-256 verification; verify the deployed bundle matches manifest.json.");
        }

        AibouPakArchive archive = AibouPakArchive.Open(new MemoryStream(bytes, writable: false));
        bool disposeArchive;
        lock (_gate)
        {
            disposeArchive = holder.Retired && holder.LevelReferences == 0 && holder.ActiveReaders == 0;
            if (disposeArchive)
            {
                RemoveHolderLocked(package.FileName, holder);
            }
            else
            {
                TrackArchive(holder, archive);
            }
        }

        if (disposeArchive)
        {
            archive.Dispose();
            throw new OperationCanceledException("The level bundle reference was released before loading completed.");
        }
    }

    private void ReleaseReader(BundleArchive holder)
    {
        AibouPakArchive? dispose = null;
        lock (_gate)
        {
            holder.ActiveReaders--;
            if (holder.ActiveReaders == 0 && holder.LevelReferences == 0)
            {
                holder.Retired = true;
                dispose = RetireLocked(holder.Package.FileName, holder);
            }
        }

        if (dispose is not null)
        {
            dispose.Dispose();
        }
    }

    [return: Owned]
    private AibouPakArchive? RetireLocked(string file, BundleArchive holder)
    {
        if (!holder.Retired || holder.LevelReferences != 0 || holder.ActiveReaders != 0)
        {
            return null;
        }

        RemoveHolderLocked(file, holder);
        AibouPakArchive? archive = holder.Archive;
        holder.Archive = null;
        return archive;
    }

    private void RemoveHolderLocked(string file, BundleArchive holder)
    {
        if (_archives.TryGetValue(file, out BundleArchive? current) && ReferenceEquals(current, holder))
        {
            _archives.Remove(file);
        }
    }

    private static void TrackArchive(BundleArchive holder, [TransfersOwnership] AibouPakArchive archive) =>
        holder.Archive = archive;

    private static string NormalizeLevelUri(string levelUri)
    {
        string path = levelUri.Trim();
        if (path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            path = path[Prefix.Length..];
        }

        path = path.Replace('\\', '/').TrimStart('/');
        if (path.StartsWith("Content/", StringComparison.OrdinalIgnoreCase))
        {
            path = path["Content/".Length..];
        }

        if (path.EndsWith(".aiboulvl.json", StringComparison.OrdinalIgnoreCase))
        {
            path = path[..^".json".Length];
        }

        if (path.Split('/').Any(static part => part is "" or "." or ".."))
        {
            throw new ArgumentException($"Invalid level URI '{levelUri}'.", nameof(levelUri));
        }

        return path;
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
}
