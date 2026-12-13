namespace Aibou.Content;

/// <summary>Represents file system content provider.</summary>
public sealed class FileSystemContentProvider : IContentProvider
{
    private readonly string _rootDirectory;
    /// <summary>Gets the name.</summary>
    public string Name => "FileSystem";

    /// <summary>Initializes a new instance of <see cref="FileSystemContentProvider"/>.</summary>
    public FileSystemContentProvider(string? rootDirectory = null)
    {
        _rootDirectory = rootDirectory ?? AppContext.BaseDirectory;
    }

    /// <summary>Performs the can handle operation.</summary>
    public bool CanHandle(string uri) =>
        !uri.Contains("://", StringComparison.Ordinal) ||
        uri.StartsWith("file://", StringComparison.OrdinalIgnoreCase);

    /// <summary>Performs the open read async operation.</summary>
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
