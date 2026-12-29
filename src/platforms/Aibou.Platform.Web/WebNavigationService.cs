using Aibou.Platform;

namespace Aibou.Platform.Web;

/// <summary>Implements browser history navigation and safe external links for the Web platform.</summary>
public sealed class WebNavigationService : IPlatformNavigation
{
    private static readonly Uri ApplicationBaseUri = new("https://aibou.invalid/");
    private readonly Action<string, bool> _navigate;
    private readonly Action<string> _openExternalUrl;
    private string _currentPath = "/";

    /// <inheritdoc />
    public string CurrentPath => _currentPath;

    /// <inheritdoc />
    public event Action<string>? LocationChanged;

    /// <summary>Initializes a new instance of <see cref="WebNavigationService"/>.</summary>
    public WebNavigationService()
        : this(
            static (path, replace) =>
            {
                if (OperatingSystem.IsBrowser())
                {
                    if (WebPlatformInterop.IsInitialized)
                    {
                        WebPlatformInterop.Navigate(path, replace);
                    }
                }
            },
            static url =>
            {
                if (OperatingSystem.IsBrowser())
                {
                    if (WebPlatformInterop.IsInitialized)
                    {
                        WebPlatformInterop.OpenExternalUrl(url);
                    }
                }
            })
    {
    }

    internal WebNavigationService(Action<string, bool> navigate, Action<string> openExternalUrl)
    {
        _navigate = navigate;
        _openExternalUrl = openExternalUrl;
    }

    /// <inheritdoc />
    public void Navigate(string path, bool replace = false)
    {
        string normalizedPath = NormalizePath(path);
        _navigate(normalizedPath, replace);
        SetCurrentPath(normalizedPath);
    }

    /// <inheritdoc />
    public void OpenExternalUrl(string url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? target) ||
            (target.Scheme != Uri.UriSchemeHttp && target.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(target.Host))
        {
            throw new ArgumentException("External URLs must use the http or https scheme.", nameof(url));
        }

        _openExternalUrl(target.AbsoluteUri);
    }

    internal void NotifyLocationChanged(string path) => SetCurrentPath(NormalizePath(path));

    internal static string NormalizePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        bool isAbsoluteUrl =
            path.StartsWith("//", StringComparison.Ordinal) ||
            path.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ||
            (!path.StartsWith('/', StringComparison.Ordinal) && Uri.TryCreate(path, UriKind.Absolute, out _));
        if (path.Contains('\\', StringComparison.Ordinal) || isAbsoluteUrl)
        {
            throw new ArgumentException("Navigation must use an application-relative path.", nameof(path));
        }

        if (!path.StartsWith('/', StringComparison.Ordinal) &&
            !path.StartsWith('?', StringComparison.Ordinal) &&
            !path.StartsWith('#', StringComparison.Ordinal))
        {
            path = "/" + path;
        }

        Uri resolved;
        try
        {
            resolved = new Uri(ApplicationBaseUri, path);
        }
        catch (UriFormatException exception)
        {
            throw new ArgumentException("The application path is invalid.", nameof(path), exception);
        }

        if (resolved.Scheme != ApplicationBaseUri.Scheme ||
            !string.Equals(resolved.Host, ApplicationBaseUri.Host, StringComparison.Ordinal))
        {
            throw new ArgumentException("Navigation must stay within the application origin.", nameof(path));
        }

        return resolved.PathAndQuery + resolved.Fragment;
    }

    private void SetCurrentPath(string path)
    {
        if (string.Equals(_currentPath, path, StringComparison.Ordinal))
        {
            return;
        }

        _currentPath = path;
        LocationChanged?.Invoke(path);
    }
}
