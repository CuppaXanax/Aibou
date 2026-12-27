namespace Aibou.Platform;

/// <summary>An item whose contents are opened on demand through a caller-provided stream factory.</summary>
public sealed class StreamDataItem : IDataItem
{
    private readonly Func<CancellationToken, ValueTask<Stream>> _openRead;
    private readonly Func<bool> _isRevoked;

    /// <inheritdoc />
    public string Name { get; }
    /// <inheritdoc />
    public string ContentType { get; }
    /// <inheritdoc />
    public long? Length { get; }

    /// <summary>Creates an item backed by an asynchronous stream factory.</summary>
    public StreamDataItem(
        string name,
        string contentType,
        long? length,
        Func<CancellationToken, ValueTask<Stream>> openReadAsync)
        : this(name, contentType, length, openReadAsync, static () => false)
    {
    }

    internal StreamDataItem(
        string name,
        string contentType,
        long? length,
        Func<CancellationToken, ValueTask<Stream>> openReadAsync,
        Func<bool> isRevoked)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ArgumentNullException.ThrowIfNull(openReadAsync);
        Name = name;
        ContentType = contentType;
        Length = length;
        _openRead = openReadAsync;
        _isRevoked = isRevoked;
    }

    /// <inheritdoc />
    public ValueTask<Stream> OpenReadAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isRevoked(), this);
        cancellationToken.ThrowIfCancellationRequested();
        return _openRead(cancellationToken);
    }
}
