using Aibou.Core.Reload;

namespace Aibou.Development;

/// <summary>
/// Watches a local content root directory for asset file modifications, debounces rapid editor save bursts
/// (including temporary-file write and rename sequences), and drains normalized <see cref="AssetChange"/> notifications
/// on the main thread with zero allocations when idle.
/// </summary>
public sealed class FileSystemChangeSource : IChangeSource, IDisposable
{
    private static readonly TimeSpan DefaultDebounceWindow = TimeSpan.FromMilliseconds(75);

    private readonly object _gate = new();
    private readonly Dictionary<string, PendingChange> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<AssetChange> _readyScratch = new();
    private readonly List<string> _keysToRemove = new();
    private readonly long _debounceMs;
    private readonly FileSystemWatcher? _watcher;
    private int _pendingCount;
    private bool _disposed;

    /// <summary>
    /// Gets the full path of the watched content root directory.
    /// </summary>
    public string ContentRoot { get; }

    /// <summary>
    /// Gets a value indicating whether an underlying filesystem watcher is actively monitoring <see cref="ContentRoot"/>.
    /// </summary>
    public bool IsWatching => _watcher is not null && !_disposed && _watcher.EnableRaisingEvents;

    /// <summary>
    /// Initializes a new instance of <see cref="FileSystemChangeSource"/> for <paramref name="contentRoot"/>.
    /// Gracefully operates as a no-op on browser platforms or when the directory does not exist.
    /// </summary>
    /// <param name="contentRoot">The local directory path containing content assets.</param>
    /// <param name="debounceWindow">
    /// Optional debounce window used to coalesce rapid bursts of editor events for the same file. Defaults to 75 ms.
    /// </param>
    public FileSystemChangeSource(string contentRoot, TimeSpan? debounceWindow = null)
    {
        ArgumentNullException.ThrowIfNull(contentRoot);

        TimeSpan effectiveDebounce = debounceWindow ?? DefaultDebounceWindow;
        if (effectiveDebounce < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(debounceWindow), "Debounce window cannot be negative.");
        }

        _debounceMs = (long)effectiveDebounce.TotalMilliseconds;
        ContentRoot = string.IsNullOrWhiteSpace(contentRoot) ? string.Empty : Path.GetFullPath(contentRoot);

        if (OperatingSystem.IsBrowser() || string.IsNullOrEmpty(ContentRoot) || !Directory.Exists(ContentRoot))
        {
            return;
        }

        var watcher = new FileSystemWatcher(ContentRoot)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime
        };

        watcher.Changed += OnFileEvent;
        watcher.Created += OnFileEvent;
        watcher.Renamed += OnFileRenamed;
        watcher.EnableRaisingEvents = true;
        _watcher = watcher;
    }

    /// <summary>
    /// Infers the <see cref="AssetKind"/> for a file path or logical asset URI based on its file extension.
    /// </summary>
    /// <param name="pathOrUri">The file path or logical asset URI.</param>
    /// <returns>The inferred <see cref="AssetKind"/>, or <see cref="AssetKind.None"/> if unrecognized.</returns>
    public static AssetKind InferAssetKind(string? pathOrUri)
    {
        if (string.IsNullOrWhiteSpace(pathOrUri))
        {
            return AssetKind.None;
        }

        ReadOnlySpan<char> extension = Path.GetExtension(pathOrUri.AsSpan());
        if (extension.IsEmpty)
        {
            return AssetKind.None;
        }

        if (extension.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".tga", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".bmp", StringComparison.OrdinalIgnoreCase))
        {
            return AssetKind.Texture;
        }

        if (pathOrUri.EndsWith(".aiboulvl.json", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".aiboulvl", StringComparison.OrdinalIgnoreCase))
        {
            return AssetKind.Level;
        }

        if (extension.Equals(".aiboumat", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            return AssetKind.Material;
        }

        if (extension.Equals(".glb", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".gltf", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".vrm", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".pmx", StringComparison.OrdinalIgnoreCase))
        {
            return AssetKind.Model;
        }

        if (extension.Equals(".wav", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".ogg", StringComparison.OrdinalIgnoreCase))
        {
            return AssetKind.Audio;
        }

        return AssetKind.None;
    }

    /// <inheritdoc />
    public void DrainChanges(Action<AssetChange> onChange)
    {
        ArgumentNullException.ThrowIfNull(onChange);

        if (Volatile.Read(ref _pendingCount) == 0)
        {
            return;
        }

        long now = Environment.TickCount64;
        lock (_gate)
        {
            if (_pending.Count == 0)
            {
                Volatile.Write(ref _pendingCount, 0);
                return;
            }

            _readyScratch.Clear();
            _keysToRemove.Clear();

            foreach (KeyValuePair<string, PendingChange> kvp in _pending)
            {
                if (now - kvp.Value.LastEventTickMs >= _debounceMs)
                {
                    _readyScratch.Add(new AssetChange(kvp.Value.Kind, 0u, 0u, kvp.Key));
                    _keysToRemove.Add(kvp.Key);
                }
            }

            for (int i = 0; i < _keysToRemove.Count; i++)
            {
                _pending.Remove(_keysToRemove[i]);
            }

            Volatile.Write(ref _pendingCount, _pending.Count);
        }

        for (int i = 0; i < _readyScratch.Count; i++)
        {
            onChange(_readyScratch[i]);
        }

        _readyScratch.Clear();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_watcher is not null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Changed -= OnFileEvent;
            _watcher.Created -= OnFileEvent;
            _watcher.Renamed -= OnFileRenamed;
            _watcher.Dispose();
        }
    }

    private void OnFileEvent(object sender, FileSystemEventArgs e)
    {
        RecordPath(e.FullPath);
    }

    private void OnFileRenamed(object sender, RenamedEventArgs e)
    {
        RecordPath(e.FullPath);
    }

    private void RecordPath(string? fullPath)
    {
        if (_disposed || string.IsNullOrWhiteSpace(fullPath))
        {
            return;
        }

        AssetKind kind = InferAssetKind(fullPath);
        if (kind == AssetKind.None)
        {
            return;
        }

        string relativePath = Path.GetRelativePath(ContentRoot, fullPath);
        if (string.IsNullOrWhiteSpace(relativePath) || relativePath.StartsWith("..", StringComparison.Ordinal))
        {
            return;
        }

        string normalizedUri = relativePath.Replace('\\', '/').TrimStart('/');
        long now = Environment.TickCount64;

        lock (_gate)
        {
            _pending[normalizedUri] = new PendingChange(kind, now);
            Volatile.Write(ref _pendingCount, _pending.Count);
        }
    }

    private readonly record struct PendingChange(AssetKind Kind, long LastEventTickMs);
}
