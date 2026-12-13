namespace Aibou.Content;

/// <summary>Defines the contract for content provider operations.</summary>
public interface IContentProvider
{
    /// <summary>Gets the name.</summary>
    string Name { get; }
    /// <summary>Performs the can handle operation.</summary>
    bool CanHandle(string uri);
    /// <summary>Performs the open read async operation.</summary>
    Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default);
}
