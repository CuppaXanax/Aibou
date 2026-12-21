namespace Aibou.UI;

/// <summary>Receives updated retained UI accessibility trees from a <see cref="UiSurfaceHost"/>.</summary>
public interface IAccessibilityBridge
{
    /// <summary>Publishes a new immutable accessibility tree snapshot.</summary>
    /// <param name="tree">The latest tree snapshot.</param>
    void UpdateTree(UiSemanticTree tree);
}
