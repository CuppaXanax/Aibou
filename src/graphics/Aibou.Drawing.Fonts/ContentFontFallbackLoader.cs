using System.Diagnostics;
using System.Text;
using Aibou.Content;
using Aibou.Drawing;

namespace Aibou.Drawing.Fonts;

/// <summary>Loads Unicode-range font subsets on demand and composes them into a drawing font fallback chain.</summary>
/// <remarks>
/// The loader owns all subset faces it loads. Dispose it only after fallback chains returned by this instance are no longer in use.
/// Concurrent requests for a subset share one read; canceling a request stops its wait, and the shared read is canceled when no
/// callers remain or when the loader is disposed.
/// </remarks>
public sealed class ContentFontFallbackLoader : IDisposable
{
    private sealed class SubsetLoad : IDisposable
    {
        private readonly Lazy<Task<SubsetLoadResult>> _operation;
        private readonly CancellationTokenSource _cancellation = new();
        private int _waiters;
        private bool _completed;
        private bool _retired;

        public SubsetLoad(ContentFontFallbackLoader owner, string uri)
        {
            Uri = uri;
            _operation = new Lazy<Task<SubsetLoadResult>>(
                () => owner.LoadSubsetTrackedAsync(this, owner._disposeToken),
                LazyThreadSafetyMode.ExecutionAndPublication);
        }

        public Task<SubsetLoadResult> Task => _operation.Value;
        public CancellationToken CancellationToken => _cancellation.Token;
        public string Uri { get; }
        public bool IsRetired => _retired;

        public void AddWaiter() => _waiters++;

        public bool ReleaseWaiter()
        {
            _waiters--;
            if (_waiters == 0 && !_completed)
            {
                _retired = true;
                return true;
            }
            return false;
        }

        public void Cancel()
        {
            try
            {
                _cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
                Trace.WriteLine("A completed font subset load released its final waiter during cancellation.");
            }
        }

        public void MarkCompleted()
        {
            _completed = true;
            _cancellation.Dispose();
        }

        public void Dispose() => MarkCompleted();
    }

    private sealed record SubsetLoadResult(TrueTypeFontFace? Face, Exception? Failure);

    private const int MaximumFontBytes = 64 * 1024 * 1024;
    private const int FontStreamCopyBufferBytes = 81_920;
    private readonly IContentProvider _contentProvider;
    private readonly DrawingFontUnicodeSubset[] _subsets;
    private readonly Dictionary<string, SubsetLoad> _loads = new(StringComparer.Ordinal);
    private readonly List<TrueTypeFontFace> _ownedFaces = [];
    private readonly object _gate = new();
    private readonly CancellationTokenSource _disposeCancellation = new();
    private readonly CancellationToken _disposeToken;
    private bool _disposed;

    /// <summary>Creates a loader for the supplied font subset manifest.</summary>
    public ContentFontFallbackLoader(IContentProvider contentProvider, IEnumerable<DrawingFontUnicodeSubset> subsets)
    {
        _contentProvider = contentProvider ?? throw new ArgumentNullException(nameof(contentProvider));
        ArgumentNullException.ThrowIfNull(subsets);
        _subsets = subsets.OrderBy(static subset => subset?.StartCodePoint ?? -1).ToArray();
        _disposeToken = _disposeCancellation.Token;
        if (_subsets.Any(static subset => subset is null))
        {
            throw new ArgumentException("Subset entries cannot be null.", nameof(subsets));
        }
    }

    /// <summary>
    /// Loads only the subsets required by <paramref name="text"/> and returns a fallback chain with the supplied faces first.
    /// </summary>
    public async Task<DrawingFontFallbackChain> LoadFallbackChainAsync(
        IEnumerable<IDrawingFontFace> primaryFaces,
        ReadOnlyMemory<char> text,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(primaryFaces);
        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfDisposed();

        List<IDrawingFontFace> chainFaces = [];
        foreach (IDrawingFontFace face in primaryFaces)
        {
            ArgumentNullException.ThrowIfNull(face);
            chainFaces.Add(face);
            if (chainFaces.Count > 255)
            {
                throw new ArgumentOutOfRangeException(nameof(primaryFaces), "A fallback chain cannot contain more than 255 faces.");
            }
        }
        if (chainFaces.Count == 0)
        {
            throw new ArgumentException("At least one primary or fallback face is required.", nameof(primaryFaces));
        }

        HashSet<string> requestedUris = [];
        ReadOnlySpan<char> remaining = text.Span;
        while (!remaining.IsEmpty)
        {
            System.Buffers.OperationStatus status = Rune.DecodeFromUtf16(remaining, out Rune rune, out int consumed);
            if (status == System.Buffers.OperationStatus.Done)
            {
                int codePoint = rune.Value;
                foreach (DrawingFontUnicodeSubset subset in _subsets)
                {
                    if (subset.StartCodePoint > codePoint)
                    {
                        break;
                    }

                    if (subset.EndCodePoint >= codePoint)
                    {
                        requestedUris.Add(subset.Uri);
                    }
                }
                remaining = remaining[consumed..];
            }
            else
            {
                remaining = remaining[Math.Max(consumed, 1)..];
            }
        }

        List<string> orderedUris = [];
        HashSet<string> addedUris = [];
        foreach (DrawingFontUnicodeSubset subset in _subsets)
        {
            if (requestedUris.Contains(subset.Uri) && addedUris.Add(subset.Uri))
            {
                orderedUris.Add(subset.Uri);
            }
        }
        if (chainFaces.Count + orderedUris.Count > 255)
        {
            throw new ArgumentOutOfRangeException(nameof(primaryFaces), "A fallback chain cannot contain more than 255 faces.");
        }

        Task<TrueTypeFontFace>[] loads = new Task<TrueTypeFontFace>[orderedUris.Count];
        for (int i = 0; i < orderedUris.Count; i++)
        {
            loads[i] = GetSubsetAsync(orderedUris[i], cancellationToken);
        }

        TrueTypeFontFace[] loadedFaces = await Task.WhenAll(loads).ConfigureAwait(false);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            chainFaces.AddRange(loadedFaces);
        }

        return new DrawingFontFallbackChain(chainFaces.ToArray());
    }

    /// <summary>Releases loaded font faces and cancels outstanding subset reads.</summary>
    public void Dispose()
    {
        TrueTypeFontFace[] faces;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            faces = _ownedFaces.ToArray();
            _ownedFaces.Clear();
        }

        _disposeCancellation.Cancel();
        foreach (TrueTypeFontFace face in faces)
        {
            face.Dispose();
        }
        _disposeCancellation.Dispose();
    }

    private async Task<TrueTypeFontFace> GetSubsetAsync(string uri, CancellationToken cancellationToken)
    {
        SubsetLoad load;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_loads.TryGetValue(uri, out load!) || load.IsRetired)
            {
                load = new SubsetLoad(this, uri);
                _loads[uri] = load;
            }
            load.AddWaiter();
        }

        try
        {
            SubsetLoadResult result = await load.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (result.Failure is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(result.Failure).Throw();
            }
            return result.Face!;
        }
        finally
        {
            bool cancel;
            lock (_gate)
            {
                cancel = load.ReleaseWaiter();
                if (cancel && _loads.TryGetValue(uri, out SubsetLoad? current) && ReferenceEquals(current, load))
                {
                    _loads.Remove(uri);
                }
            }

            if (cancel)
            {
                load.Cancel();
            }
        }
    }

    private async Task<SubsetLoadResult> LoadSubsetTrackedAsync(
        SubsetLoad load,
        CancellationToken disposeToken)
    {
        try
        {
            using CancellationTokenSource linkedCancellation =
                CancellationTokenSource.CreateLinkedTokenSource(disposeToken, load.CancellationToken);
            TrueTypeFontFace face = await LoadSubsetAsync(load, linkedCancellation.Token).ConfigureAwait(false);
            return new SubsetLoadResult(face, null);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            lock (_gate)
            {
                if (_loads.TryGetValue(load.Uri, out SubsetLoad? current) && ReferenceEquals(current, load))
                {
                    _loads.Remove(load.Uri);
                }
            }
            return new SubsetLoadResult(null, exception);
        }
        finally
        {
            lock (_gate)
            {
                load.Dispose();
            }
        }
    }

    private async Task<TrueTypeFontFace> LoadSubsetAsync(SubsetLoad load, CancellationToken cancellationToken)
    {
        string uri = load.Uri;
        cancellationToken.ThrowIfCancellationRequested();
        if (!_contentProvider.CanHandle(uri))
        {
            throw new FileNotFoundException($"The content provider cannot resolve font subset '{uri}'.", uri);
        }

        await using Stream source = await _contentProvider.OpenReadAsync(uri, cancellationToken).ConfigureAwait(false);
        using MemoryStream data = new();
        byte[] buffer = new byte[FontStreamCopyBufferBytes];
        while (true)
        {
            int read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            if (data.Length > MaximumFontBytes - read)
            {
                throw new InvalidDataException($"Font subset '{uri}' exceeds the supported size limit.");
            }
            await data.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        TrueTypeFontFace face;
        try
        {
            face = new TrueTypeFontFace(data.ToArray());
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or IndexOutOfRangeException or OverflowException)
        {
            throw new InvalidDataException($"Font subset '{uri}' contains malformed font data.", exception);
        }

        lock (_gate)
        {
            if (_disposed || load.IsRetired)
            {
                face.Dispose();
                throw _disposed
                    ? new ObjectDisposedException(nameof(ContentFontFallbackLoader))
                    : new OperationCanceledException("The font subset load was retired after its final caller canceled.", cancellationToken);
            }
            _ownedFaces.Add(face);
        }
        return face;
    }

    private void ThrowIfDisposed()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
        }
    }
}
