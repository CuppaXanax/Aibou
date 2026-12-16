using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Animation.Rigging.Nodes;

/// <summary>
/// Applies volume-preserving squash-and-stretch (<c>lateralScale = 1 / sqrt(axialScale)</c>) along a bone axis,
/// driven either by a named curve/float control (such as a limb stretch ratio) or by <see cref="StretchRatio"/>.
/// </summary>
public sealed class SquashStretchNode : IRigNode
{
    private readonly int[] _boneIndices;

    /// <summary>
    /// Initializes a new <see cref="SquashStretchNode"/>.
    /// </summary>
    /// <param name="name">The node name.</param>
    /// <param name="boneIndices">The bone indices to scale.</param>
    public SquashStretchNode(string name, ReadOnlySpan<int> boneIndices)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Node name must not be empty.", nameof(name));
        }

        if (boneIndices.IsEmpty)
        {
            throw new ArgumentException("SquashStretchNode requires at least one bone.", nameof(boneIndices));
        }

        Name = name;
        _boneIndices = boneIndices.ToArray();
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the local bone axis along which squash-and-stretch is applied (default <c>+Y</c>).</summary>
    public Vector3 StretchAxis { get; set; } = Vector3.UnitY;

    /// <summary>
    /// Gets or sets an optional curve or float control name supplying the axial stretch ratio.
    /// When unset or not found, <see cref="StretchRatio"/> is used.
    /// </summary>
    public string? DriverCurveName { get; set; }

    /// <summary>Gets or sets the direct axial stretch ratio used when <see cref="DriverCurveName"/> is not active.</summary>
    public float StretchRatio { get; set; } = 1f;

    /// <summary>Gets or sets the minimum clamped axial scale factor (default <c>0.25</c>).</summary>
    public float MinScale { get; set; } = 0.25f;

    /// <summary>Gets or sets the maximum clamped axial scale factor (default <c>4.0</c>).</summary>
    public float MaxScale { get; set; } = 4f;

    /// <summary>
    /// Gets or sets the volume preservation exponent in <c>[0, 1]</c>.
    /// At <c>1.0</c>, <c>lateralScale = 1 / sqrt(axialScale)</c> so <c>sx * sy * sz == 1.0</c>.
    /// </summary>
    public float VolumePreservation { get; set; } = 1f;

    /// <inheritdoc />
    public void Evaluate(RigEvaluationContext context)
    {
        RigHierarchy hierarchy = context.Hierarchy;
        int boneCount = hierarchy.BoneCount;

        float rawRatio = StretchRatio;
        if (!string.IsNullOrEmpty(DriverCurveName) && hierarchy.TryGetScalar(DriverCurveName, out float driven))
        {
            rawRatio = driven;
        }

        float minS = MathF.Max(1e-3f, MinScale);
        float maxS = MathF.Max(minS, MaxScale);
        float axial = RigTransformMath.ClampFinite(rawRatio, minS, maxS);
        float volumeExp = System.Math.Clamp(VolumePreservation, 0f, 1f);
        float lateral = MathF.Pow(1f / MathF.Sqrt(axial), volumeExp);

        Vector3 axis = StretchAxis.NormalizeSafe(Vector3.UnitY);
        float ax = MathF.Abs(axis.X);
        float ay = MathF.Abs(axis.Y);
        float az = MathF.Abs(axis.Z);

        Vector3 scale;
        if (ax >= ay && ax >= az)
        {
            scale = new Vector3(axial, lateral, lateral);
        }
        else if (ay >= ax && ay >= az)
        {
            scale = new Vector3(lateral, axial, lateral);
        }
        else
        {
            scale = new Vector3(lateral, lateral, axial);
        }

        for (int i = 0; i < _boneIndices.Length; i++)
        {
            int boneIdx = _boneIndices[i];
            if ((uint)boneIdx >= (uint)boneCount)
            {
                continue;
            }

            Transform local = hierarchy.GetBoneLocalTransform(boneIdx);
            hierarchy.SetBoneLocalTransform(boneIdx, new Transform(local.Position, local.Rotation, scale));
        }
    }
}
