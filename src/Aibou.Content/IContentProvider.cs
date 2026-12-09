namespace Aibou.Content;

public interface IContentProvider
{
    string Name { get; }
    bool CanHandle(string uri);
    Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default);
}
