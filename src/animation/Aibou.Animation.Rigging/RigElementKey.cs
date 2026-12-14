namespace Aibou.Animation.Rigging;

/// <summary>
/// Uniquely identifies an element inside a <see cref="RigHierarchy"/> by its kind and name.
/// </summary>
/// <param name="Kind">The element category.</param>
/// <param name="Name">The element name within its category.</param>
public readonly record struct RigElementKey(RigElementKind Kind, string Name)
{
    /// <summary>Gets a value indicating whether this key references a non-empty element name.</summary>
    public bool IsValid => !string.IsNullOrEmpty(Name);

    /// <summary>Creates a key referencing a bone element.</summary>
    /// <param name="name">The bone name.</param>
    /// <returns>A bone element key.</returns>
    public static RigElementKey Bone(string name) => new(RigElementKind.Bone, name);

    /// <summary>Creates a key referencing a control element.</summary>
    /// <param name="name">The control name.</param>
    /// <returns>A control element key.</returns>
    public static RigElementKey Control(string name) => new(RigElementKind.Control, name);

    /// <summary>Creates a key referencing a null helper element.</summary>
    /// <param name="name">The null element name.</param>
    /// <returns>A null element key.</returns>
    public static RigElementKey Null(string name) => new(RigElementKind.Null, name);

    /// <summary>Creates a key referencing a scalar curve element.</summary>
    /// <param name="name">The curve name.</param>
    /// <returns>A curve element key.</returns>
    public static RigElementKey Curve(string name) => new(RigElementKind.Curve, name);
}
