namespace Aibou.Content.Cooking;

/// <summary>Provides a stable identity for external tools that affect a cooker's output.</summary>
public interface IAssetCookerToolIdentity
{
    /// <summary>Gets a deterministic identity for the toolchain used by this cooker.</summary>
    string GetToolIdentity();
}
