namespace Aibou.Development;

/// <summary>
/// Configuration options for <see cref="DevelopmentHostExtensions.AddDevelopmentHotReload"/>.
/// </summary>
public sealed class DevelopmentHotReloadOptions
{
    /// <summary>
    /// Gets or sets the local content directory watched by <see cref="FileSystemChangeSource"/>.
    /// When <see langword="null"/>, falls back to <see cref="Aibou.Content.ContentSystemOptions.ContentRoot"/> if registered.
    /// </summary>
    public string? ContentRoot { get; set; }

    /// <summary>
    /// Gets or sets the debounce window applied to local filesystem notifications. Defaults to 75 ms.
    /// </summary>
    public TimeSpan DebounceWindow { get; set; } = TimeSpan.FromMilliseconds(75);

    /// <summary>
    /// Gets or sets a value indicating whether .NET Hot Reload metadata updates are monitored via <see cref="MetadataUpdateChangeSource"/>.
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool EnableMetadataUpdates { get; set; } = true;

    /// <summary>
    /// Gets or sets the optional remote WebSocket endpoint URI (for example <c>ws://localhost:5179/aibou-reload/</c>)
    /// to receive pushed asset payloads via <see cref="RemoteChangeSource"/>.
    /// </summary>
    public Uri? RemoteEndpoint { get; set; }

    /// <summary>
    /// Gets or sets the reconnect delay used by <see cref="RemoteChangeSource"/> after a disconnect. Defaults to 1 second.
    /// </summary>
    public TimeSpan RemoteReconnectDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Gets or sets an optional callback invoked when an asynchronous asset reload fails.
    /// </summary>
    public Action<Exception>? OnReloadError { get; set; }

    /// <summary>Validates options before any development resources are created.</summary>
    public void Validate()
    {
        if (DebounceWindow <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(DebounceWindow), "The debounce window must be positive.");
        }

        if (RemoteReconnectDelay <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(RemoteReconnectDelay), "The reconnect delay must be positive.");
        }

        if (RemoteEndpoint is not null &&
            (!RemoteEndpoint.IsAbsoluteUri ||
             (RemoteEndpoint.Scheme != Uri.UriSchemeWs && RemoteEndpoint.Scheme != Uri.UriSchemeWss)))
        {
            throw new ArgumentException("RemoteEndpoint must be an absolute ws:// or wss:// URI.", nameof(RemoteEndpoint));
        }
    }
}
