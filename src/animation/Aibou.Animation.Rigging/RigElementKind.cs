namespace Aibou.Animation.Rigging;

/// <summary>
/// Identifies the category of an element stored inside a <see cref="RigHierarchy"/>.
/// </summary>
public enum RigElementKind
{
    /// <summary>A skeletal bone backed by an <see cref="Content.Assets.AibouSkeleton"/> joint.</summary>
    Bone = 0,

    /// <summary>An animator-facing control transform, scalar, or boolean.</summary>
    Control = 1,

    /// <summary>An auxiliary transform helper node used for space pivots or offsets.</summary>
    Null = 2,

    /// <summary>A named scalar animation curve channel.</summary>
    Curve = 3,
}
