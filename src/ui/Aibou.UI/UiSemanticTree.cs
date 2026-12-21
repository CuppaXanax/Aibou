namespace Aibou.UI;

/// <summary>An immutable, versioned snapshot of a retained UI semantics tree.</summary>
public sealed class UiSemanticTree
{
    internal UiSemanticTree(ulong version, UiSemanticsNode? root)
    {
        Version = version;
        Root = root;
    }

    /// <summary>Gets the monotonically increasing version of this snapshot.</summary>
    public ulong Version { get; }

    /// <summary>Gets the visible root node, or <see langword="null"/> when the UI root is hidden.</summary>
    public UiSemanticsNode? Root { get; }
}
