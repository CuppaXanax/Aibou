namespace Aibou.Core.Reload;

/// <summary>
/// Defines a producer of asset change notifications, such as a local file watcher or a remote byte-push transport.
/// </summary>
public interface IChangeSource
{
    /// <summary>
    /// Drains all pending asset changes and forwards each one to <paramref name="onChange"/>.
    /// </summary>
    /// <param name="onChange">The callback invoked for each pending change.</param>
    void DrainChanges(Action<AssetChange> onChange);
}
