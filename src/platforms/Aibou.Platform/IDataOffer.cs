namespace Aibou.Platform;

/// <summary>A revocable set of data capabilities offered by a drag or clipboard operation.</summary>
public interface IDataOffer : IDisposable
{
    /// <summary>Gets the formats available in this offer.</summary>
    IReadOnlyList<string> Formats { get; }
    /// <summary>Gets the capability-scoped items in this offer.</summary>
    IReadOnlyList<IDataItem> Items { get; }
    /// <summary>Determines whether the specified format is available.</summary>
    bool ContainsFormat(string format);
    /// <summary>Opens a stream for the specified format, or returns null when it is unavailable.</summary>
    ValueTask<Stream?> TryOpenFormatAsync(string format, CancellationToken cancellationToken = default);
}
