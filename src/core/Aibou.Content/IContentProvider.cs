namespace Aibou.Content;

/// <summary>Defines the contract for content provider operations.</summary>
public interface IContentProvider
{
    /// <summary>Gets the provider identifier used for diagnostics and URI-provider selection.</summary>
    string Name { get; }
    /// <summary>Reports whether this provider can resolve the specified content URI.</summary>
    bool CanHandle(string uri);
    /// <summary>Opens the requested content URI for asynchronous reading.</summary>
    Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default);
}
