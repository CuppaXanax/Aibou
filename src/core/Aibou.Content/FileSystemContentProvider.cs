namespace Aibou.Content;

/// <summary>Resolves content URIs beneath a configured filesystem root and opens their files for asynchronous reads.</summary>
public sealed class FileSystemContentProvider : IContentProvider
{
    private readonly string _rootDirectory;
    /// <inheritdoc />
    public string Name => "FileSystem";

    /// <summary>Initializes a new instance of <see cref="FileSystemContentProvider"/>.</summary>
    public FileSystemContentProvider(string? rootDirectory = null)
    {
        _rootDirectory = rootDirectory ?? AppContext.BaseDirectory;
    }

    /// <summary>Reports whether this provider can resolve the specified content URI.</summary>
    public bool CanHandle(string uri) =>
        !uri.Contains("://", StringComparison.Ordinal) ||
        uri.StartsWith("file://", StringComparison.OrdinalIgnoreCase);

    internal string ResolvePath(string uri)
    {
        string path = uri.StartsWith("file://", StringComparison.OrdinalIgnoreCase)
            ? uri["file://".Length..]
            : uri;

        if (!Path.IsPathRooted(path))
        {
            path = Path.Combine(_rootDirectory, path);
        }

        return path;
    }

    /// <summary>Opens the requested content URI for asynchronous reading.</summary>
    public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
    {
        Stream fs = new FileStream(ResolvePath(uri), FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
        return Task.FromResult(fs);
    }
}
