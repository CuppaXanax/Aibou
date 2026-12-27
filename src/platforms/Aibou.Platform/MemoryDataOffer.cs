using System.Collections.ObjectModel;

namespace Aibou.Platform;

/// <summary>A small in-memory data offer useful for callers, tests, and platform bridges.</summary>
public sealed class MemoryDataOffer : IDataOffer
{
    private readonly ReadOnlyCollection<string> _formats;
    private readonly ReadOnlyCollection<IDataItem> _items;
    private readonly Dictionary<string, byte[]> _formatData;
    private bool _disposed;

    /// <inheritdoc />
    public IReadOnlyList<string> Formats
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _formats;
        }
    }
    /// <inheritdoc />
    public IReadOnlyList<IDataItem> Items
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _items;
        }
    }

    /// <summary>Creates an in-memory offer from items and named format payloads.</summary>
    public MemoryDataOffer(
        IEnumerable<IDataItem>? items = null,
        IEnumerable<KeyValuePair<string, ReadOnlyMemory<byte>>>? formats = null)
    {
        IDataItem[] sourceItems = items?.ToArray() ?? [];
        var formatData = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        if (formats is not null)
        {
            foreach ((string format, ReadOnlyMemory<byte> bytes) in formats)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(format);
                formatData[format] = bytes.ToArray();
            }
        }

        _formats = Array.AsReadOnly(formatData.Keys.ToArray());
        _items = Array.AsReadOnly(sourceItems
            .Select(item => (IDataItem)new StreamDataItem(
                item.Name,
                item.ContentType,
                item.Length,
                item.OpenReadAsync,
                () => _disposed))
            .ToArray());
        _formatData = formatData;
    }

    /// <inheritdoc />
    public bool ContainsFormat(string format)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _formatData.ContainsKey(format);
    }

    /// <inheritdoc />
    public ValueTask<Stream?> TryOpenFormatAsync(string format, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult<Stream?>(
            _formatData.TryGetValue(format, out byte[]? bytes) ? new MemoryStream(bytes, writable: false) : null);
    }

    /// <inheritdoc />
    public void Dispose() => _disposed = true;
}
