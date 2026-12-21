namespace Aibou.Platform;

/// <summary>An immutable, versioned retained accessibility hierarchy.</summary>
public sealed class AccessibilityTreeSnapshot
{
    /// <summary>Creates a versioned accessibility tree snapshot.</summary>
    public AccessibilityTreeSnapshot(ulong version, AccessibilityNodeSnapshot? root)
    {
        Version = version;
        Root = root;
    }

    /// <summary>Gets the monotonically increasing tree version.</summary>
    public ulong Version { get; }
    /// <summary>Gets the visible root node, or <see langword="null"/>.</summary>
    public AccessibilityNodeSnapshot? Root { get; }
}
