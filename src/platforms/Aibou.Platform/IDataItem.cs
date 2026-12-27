namespace Aibou.Platform;

/// <summary>A capability-scoped item in a data offer.</summary>
public interface IDataItem
{
    /// <summary>Gets the display name of the item.</summary>
    string Name { get; }
    /// <summary>Gets the media type of the item.</summary>
    string ContentType { get; }
    /// <summary>Gets the known length of the item, if available.</summary>
    long? Length { get; }
    /// <summary>Opens a readable stream for this item.</summary>
    ValueTask<Stream> OpenReadAsync(CancellationToken cancellationToken = default);
}
