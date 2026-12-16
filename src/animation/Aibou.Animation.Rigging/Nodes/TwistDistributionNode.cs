using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Animation.Rigging.Nodes;

/// <summary>
/// Distributes twist rotation from a driver bone across one or more twist bones (such as forearm, upper-arm,
/// or spine twist joints) using <see cref="QuaternionMathExtensions.DecomposeSwingTwist"/> at zero allocations.
/// </summary>
public sealed class TwistDistributionNode : IRigNode
{
    private readonly int[] _twistBoneIndices;
    private readonly float[] _twistWeights;

    /// <summary>
    /// Initializes a new <see cref="TwistDistributionNode"/> with evenly distributed twist weights.
    /// </summary>
    /// <param name="name">The node name.</param>
    /// <param name="driverBoneIndex">The source bone whose local twist drives the twist bones.</param>
    /// <param name="twistBoneIndices">The ordered twist bone indices to rotate.</param>
    public TwistDistributionNode(string name, int driverBoneIndex, ReadOnlySpan<int> twistBoneIndices)
        : this(name, driverBoneIndex, twistBoneIndices, default)
    {
    }

    /// <summary>
    /// Initializes a new <see cref="TwistDistributionNode"/> with explicit per-bone twist weights.
    /// </summary>
    /// <param name="name">The node name.</param>
    /// <param name="driverBoneIndex">The source bone whose local twist drives the twist bones.</param>
    /// <param name="twistBoneIndices">The ordered twist bone indices to rotate.</param>
    /// <param name="twistWeights">Optional per-bone twist fractions (defaults to <c>(i + 1) / (N + 1)</c>).</param>
    public TwistDistributionNode(
        string name,
        int driverBoneIndex,
        ReadOnlySpan<int> twistBoneIndices,
        ReadOnlySpan<float> twistWeights)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Node name must not be empty.", nameof(name));
        }

        if (twistBoneIndices.IsEmpty)
        {
            throw new ArgumentException("TwistDistributionNode requires at least one twist bone.", nameof(twistBoneIndices));
        }

        Name = name;
        DriverBoneIndex = driverBoneIndex;
        _twistBoneIndices = twistBoneIndices.ToArray();
        _twistWeights = new float[_twistBoneIndices.Length];

        for (int i = 0; i < _twistWeights.Length; i++)
        {
            _twistWeights[i] = i < twistWeights.Length
                ? twistWeights[i]
                : (i + 1f) / (_twistWeights.Length + 1f);
        }
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public bool Enabled { get; set; } = true;

    /// <summary>Gets the driver bone index.</summary>
    public int DriverBoneIndex { get; }

    /// <summary>Gets or sets the local twist axis (default <c>+Y</c>).</summary>
    public Vector3 TwistAxis { get; set; } = Vector3.UnitY;

    /// <summary>Gets or sets the global blend weight in <c>[0, 1]</c>.</summary>
    public float Weight { get; set; } = 1f;

    /// <inheritdoc />
    public void Evaluate(RigEvaluationContext context)
    {
        RigHierarchy hierarchy = context.Hierarchy;
        int boneCount = hierarchy.BoneCount;
        float weight = System.Math.Clamp(Weight, 0f, 1f);
        if ((uint)DriverBoneIndex >= (uint)boneCount || weight <= 0f || !float.IsFinite(weight))
        {
            return;
        }

        Transform driverRest = hierarchy.GetBoneInitialLocalTransform(DriverBoneIndex);
        Transform driverLocal = hierarchy.GetBoneLocalTransform(DriverBoneIndex);
        Quaternion delta = RigTransformMath.NormalizeOrIdentity(
            Quaternion.Conjugate(RigTransformMath.NormalizeOrIdentity(driverRest.Rotation)) *
            RigTransformMath.NormalizeOrIdentity(driverLocal.Rotation));

        Vector3 axis = TwistAxis.NormalizeSafe(Vector3.UnitY);
        delta.DecomposeSwingTwist(axis, out _, out Quaternion twist);

        // Extract signed twist angle around axis so weights > 1 or < 0 work cleanly as well.
        Vector3 v = new(twist.X, twist.Y, twist.Z);
        float sinHalf = Vector3.Dot(v, axis);
        float twistAngle = 2f * MathF.Atan2(sinHalf, twist.W);
        if (twistAngle > MathF.PI)
        {
            twistAngle -= 2f * MathF.PI;
        }

        if (twistAngle < -MathF.PI)
        {
            twistAngle += 2f * MathF.PI;
        }

        for (int i = 0; i < _twistBoneIndices.Length; i++)
        {
            int twistBone = _twistBoneIndices[i];
            if ((uint)twistBone >= (uint)boneCount)
            {
                continue;
            }

            float fraction = _twistWeights[i] * weight;
            Quaternion partialTwist = Quaternion.CreateFromAxisAngle(axis, twistAngle * fraction);
            Transform restLocal = hierarchy.GetBoneInitialLocalTransform(twistBone);
            Transform currentLocal = hierarchy.GetBoneLocalTransform(twistBone);
            Quaternion newRot = RigTransformMath.NormalizeOrIdentity(restLocal.Rotation * partialTwist);
            hierarchy.SetBoneLocalTransform(twistBone, new Transform(currentLocal.Position, newRot, currentLocal.Scale));
        }
    }
}
