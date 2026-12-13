namespace Aibou.Core.Reload;

/// <summary>
/// Defines a consumer that reacts to committed asset changes at a safe frame boundary.
/// </summary>
public interface IChangeSink
{
    /// <summary>
    /// Handles a committed asset change notification.
    /// </summary>
    /// <param name="change">The committed asset change.</param>
    void OnAssetChanged(in AssetChange change);
}
