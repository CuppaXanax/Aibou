using Aibou.Core.Math;

namespace Aibou.Animation.Rigging.Nodes;

/// <summary>
/// Describes a single parent space source and local offset for <see cref="ParentConstraintNode"/>.
/// </summary>
/// <param name="Parent">The parent element key (use <c>default</c> for world space).</param>
/// <param name="Weight">Blend weight for this parent space (<c>&gt;= 0</c>).</param>
/// <param name="Offset">The local offset transform relative to <paramref name="Parent"/>.</param>
public readonly record struct ParentConstraintSource(RigElementKey Parent, float Weight, Transform Offset)
{
    /// <summary>
    /// Initializes a parent constraint source with an identity offset.
    /// </summary>
    /// <param name="parent">The parent element key.</param>
    /// <param name="weight">Blend weight for this parent space.</param>
    public ParentConstraintSource(RigElementKey parent, float weight = 1f)
        : this(parent, weight, Transform.Identity)
    {
    }
}
