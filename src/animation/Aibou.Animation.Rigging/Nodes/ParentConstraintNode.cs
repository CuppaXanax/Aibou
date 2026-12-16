using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Animation.Rigging.Nodes;

/// <summary>
/// Multi-parent space-switching constraint that blends a target element between multiple parent spaces
/// (such as World, Pelvis, Chest, or another Control) at zero steady-state allocations.
/// </summary>
public sealed class ParentConstraintNode : IRigNode
{
    private readonly ParentConstraintSource[] _sources;

    /// <summary>
    /// Initializes a new <see cref="ParentConstraintNode"/>.
    /// </summary>
    /// <param name="name">The node name.</param>
    /// <param name="targetElement">The constrained element.</param>
    /// <param name="sources">One or more parent space sources with weights and local offsets.</param>
    public ParentConstraintNode(string name, RigElementKey targetElement, ReadOnlySpan<ParentConstraintSource> sources)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Node name must not be empty.", nameof(name));
        }

        if (sources.IsEmpty)
        {
            throw new ArgumentException("ParentConstraintNode requires at least one source.", nameof(sources));
        }

        Name = name;
        TargetElement = targetElement;
        _sources = sources.ToArray();
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public bool Enabled { get; set; } = true;

    /// <summary>Gets the constrained target element key.</summary>
    public RigElementKey TargetElement { get; }

    /// <summary>Gets or sets the global constraint blend weight in <c>[0, 1]</c>.</summary>
    public float Weight { get; set; } = 1f;

    /// <summary>Gets a read-only view of the configured parent sources.</summary>
    public ReadOnlySpan<ParentConstraintSource> Sources => _sources;

    /// <summary>Updates the blend weight of a parent source in place for zero-allocation space switching.</summary>
    /// <param name="sourceIndex">Zero-based index into <see cref="Sources"/>.</param>
    /// <param name="weight">New non-negative weight.</param>
    public void SetSourceWeight(int sourceIndex, float weight)
    {
        if ((uint)sourceIndex >= (uint)_sources.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceIndex));
        }

        ParentConstraintSource current = _sources[sourceIndex];
        _sources[sourceIndex] = current with { Weight = MathF.Max(0f, float.IsFinite(weight) ? weight : 0f) };
    }

    /// <summary>Updates the local offset of a parent source in place.</summary>
    /// <param name="sourceIndex">Zero-based index into <see cref="Sources"/>.</param>
    /// <param name="offset">New local offset transform.</param>
    public void SetSourceOffset(int sourceIndex, Transform offset)
    {
        if ((uint)sourceIndex >= (uint)_sources.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceIndex));
        }

        ParentConstraintSource current = _sources[sourceIndex];
        _sources[sourceIndex] = current with { Offset = offset };
    }

    /// <inheritdoc />
    public void Evaluate(RigEvaluationContext context)
    {
        float globalWeight = System.Math.Clamp(Weight, 0f, 1f);
        if (globalWeight <= 0f || !float.IsFinite(globalWeight))
        {
            return;
        }

        float totalWeight = 0f;
        for (int i = 0; i < _sources.Length; i++)
        {
            float w = _sources[i].Weight;
            if (w > 0f && float.IsFinite(w))
            {
                totalWeight += w;
            }
        }

        if (totalWeight <= 1e-6f)
        {
            return;
        }

        RigHierarchy hierarchy = context.Hierarchy;
        Vector3 blendedPos = Vector3.Zero;
        Vector3 blendedScale = Vector3.Zero;
        Quaternion blendedRot = default;
        Quaternion refRot = Quaternion.Identity;
        bool hasRef = false;
        float invTotal = 1f / totalWeight;

        for (int i = 0; i < _sources.Length; i++)
        {
            ParentConstraintSource src = _sources[i];
            if (src.Weight <= 0f || !float.IsFinite(src.Weight))
            {
                continue;
            }

            float normW = src.Weight * invTotal;
            Transform parentGlobal = src.Parent.IsValid
                ? hierarchy.GetGlobalTransform(src.Parent)
                : Transform.Identity;

            Transform candidate = RigTransformMath.Compose(parentGlobal, src.Offset);
            blendedPos += candidate.Position * normW;
            blendedScale += candidate.Scale * normW;

            Quaternion q = RigTransformMath.NormalizeOrIdentity(candidate.Rotation);
            if (!hasRef)
            {
                refRot = q;
                hasRef = true;
            }
            else if (Quaternion.Dot(refRot, q) < 0f)
            {
                q = new Quaternion(-q.X, -q.Y, -q.Z, -q.W);
            }

            blendedRot = new Quaternion(
                blendedRot.X + (q.X * normW),
                blendedRot.Y + (q.Y * normW),
                blendedRot.Z + (q.Z * normW),
                blendedRot.W + (q.W * normW));
        }

        Transform solved = new(blendedPos, RigTransformMath.NormalizeOrIdentity(blendedRot), blendedScale);
        if (globalWeight < 1f)
        {
            Transform current = hierarchy.GetGlobalTransform(TargetElement);
            solved = RigTransformMath.Lerp(current, solved, globalWeight);
        }

        hierarchy.SetGlobalTransform(TargetElement, solved);
    }
}
