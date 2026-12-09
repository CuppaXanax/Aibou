namespace Aibou.Content;

public sealed class FileSystemContentProvider : IContentProvider
{
    private readonly string _rootDirectory;
    public string Name => "FileSystem";

    public FileSystemContentProvider(string? rootDirectory = null)
    {
        _rootDirectory = rootDirectory ?? AppContext.BaseDirectory;
    }

    public bool CanHandle(string uri) =>
        !uri.Contains("://", StringComparison.Ordinal) ||
        uri.StartsWith("file://", StringComparison.OrdinalIgnoreCase);

    public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
    {
        string path = uri.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
            ? uri["file://".Length..]
            : uri;

        if (!Path.IsPathRooted(path))
        {
            path = Path.Combine(_rootDirectory, path);
        }

        Stream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
        return Task.FromResult(fs);
    }
}
