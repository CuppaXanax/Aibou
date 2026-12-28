namespace Aibou.Platform;

/// <summary>Provides platform-neutral browser-style navigation.</summary>
public interface IPlatformNavigation
{
    /// <summary>Gets the current application path, including query and fragment.</summary>
    string CurrentPath { get; }

    /// <summary>Navigates to an application path, optionally replacing the current history entry.</summary>
    void Navigate(string path, bool replace = false);

    /// <summary>Raised when browser history changes the current application path.</summary>
    event Action<string>? LocationChanged;

    /// <summary>Opens an HTTP or HTTPS URL outside the application.</summary>
    void OpenExternalUrl(string url);
}
