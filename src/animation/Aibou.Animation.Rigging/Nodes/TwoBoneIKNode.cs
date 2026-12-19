using System.Numerics;
using Aibou.Animation.IK;
using Aibou.Core.Math;

namespace Aibou.Animation.Rigging.Nodes;

/// <summary>
/// FK/IK blendable two-bone limb solver wrapping <see cref="TwoBoneIKSolver"/> with pole-vector control,
/// optional soft stretch, and an optional blend curve or float control.
/// </summary>
public sealed class TwoBoneIKNode : IRigNode
{
    private const float MinBoneLength = 1e-5f;

    /// <summary>
    /// Initializes a new <see cref="TwoBoneIKNode"/>.
    /// </summary>
    /// <param name="name">The node name.</param>
    /// <param name="rootBoneIndex">Root joint index (for example shoulder or hip).</param>
    /// <param name="midBoneIndex">Middle joint index (for example elbow or knee).</param>
    /// <param name="tipBoneIndex">End-effector joint index (for example wrist or ankle).</param>
    /// <param name="effectorControl">Control providing the desired IK target transform.</param>
    /// <param name="poleControl">Control providing the bend-plane pole target position.</param>
    public TwoBoneIKNode(
        string name,
        int rootBoneIndex,
        int midBoneIndex,
        int tipBoneIndex,
        RigElementKey effectorControl,
        RigElementKey poleControl)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Node name must not be empty.", nameof(name));
        }

        Name = name;
        RootBoneIndex = rootBoneIndex;
        MidBoneIndex = midBoneIndex;
        TipBoneIndex = tipBoneIndex;
        EffectorControl = effectorControl;
        PoleControl = poleControl;
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public bool Enabled { get; set; } = true;

    /// <summary>Gets the root bone index of the two-bone chain.</summary>
    public int RootBoneIndex { get; }

    /// <summary>Gets the middle bone index of the two-bone chain.</summary>
    public int MidBoneIndex { get; }

    /// <summary>Gets the tip (end-effector) bone index of the two-bone chain.</summary>
    public int TipBoneIndex { get; }

    /// <summary>Gets the target effector control key.</summary>
    public RigElementKey EffectorControl { get; }

    /// <summary>Gets the pole-vector control key.</summary>
    public RigElementKey PoleControl { get; }

    /// <summary>
    /// Gets or sets an optional curve or float control name driving the FK/IK blend weight in <c>[0, 1]</c>.
    /// When set and found in the hierarchy, this value multiplies <see cref="Weight"/>.
    /// </summary>
    public string? BlendCurveName { get; set; }

    /// <summary>Gets or sets the base FK/IK blend weight in <c>[0, 1]</c> (<c>0</c> = pure FK, <c>1</c> = full IK).</summary>
    public float Weight { get; set; } = 1f;

    /// <summary>
    /// Gets or sets the maximum allowed limb stretch ratio (<c>&gt;= 1</c>). Values above <c>1</c> enable soft stretch
    /// when the target exceeds the limb's rest length.
    /// </summary>
    public float MaxStretch { get; set; } = 1f;

    /// <summary>Gets or sets a value indicating whether the tip bone rotation blends toward the effector control rotation.</summary>
    public bool MatchEffectorRotation { get; set; } = true;

    /// <summary>
    /// Gets or sets an optional output curve name that receives the computed limb stretch ratio (<c>&gt;= 1</c>)
    /// for driving downstream nodes such as <see cref="SquashStretchNode"/>.
    /// </summary>
    public string? StretchRatioOutputCurveName { get; set; }

    /// <inheritdoc />
    public void Evaluate(RigEvaluationContext context)
    {
        RigHierarchy hierarchy = context.Hierarchy;
        int boneCount = hierarchy.BoneCount;
        if ((uint)RootBoneIndex >= (uint)boneCount ||
            (uint)MidBoneIndex >= (uint)boneCount ||
            (uint)TipBoneIndex >= (uint)boneCount)
        {
            return;
        }

        float effectiveWeight = System.Math.Clamp(Weight, 0f, 1f);
        if (!string.IsNullOrEmpty(BlendCurveName) && hierarchy.TryGetScalar(BlendCurveName, out float curveWeight))
        {
            effectiveWeight *= System.Math.Clamp(curveWeight, 0f, 1f);
        }

        Transform midRestLocal = hierarchy.GetBoneInitialLocalTransform(MidBoneIndex);
        Transform tipRestLocal = hierarchy.GetBoneInitialLocalTransform(TipBoneIndex);

        if (effectiveWeight <= 0f || !float.IsFinite(effectiveWeight))
        {
            WriteStretchRatio(hierarchy, 1f);
            return;
        }

        Transform rootGlobal = hierarchy.GetBoneGlobalTransform(RootBoneIndex);
        Transform targetGlobal = hierarchy.GetGlobalTransform(EffectorControl);
        Transform poleGlobal = hierarchy.GetGlobalTransform(PoleControl);

        // Apply soft stretch relative to rest bone lengths so repeated frames never compound.
        float maxStretch = MathF.Max(1f, MaxStretch);
        float stretchRatio = 1f;
        if (maxStretch > 1f)
        {
            float upperRestLen = midRestLocal.Position.Length();
            float lowerRestLen = tipRestLocal.Position.Length();
            float totalRestLen = upperRestLen + lowerRestLen;
            if (totalRestLen > MinBoneLength)
            {
                float targetDist = Vector3.Distance(rootGlobal.Position, targetGlobal.Position);
                if (targetDist > totalRestLen)
                {
                    float desiredStretch = System.Math.Clamp(targetDist / totalRestLen, 1f, maxStretch);
                    stretchRatio = 1f + ((desiredStretch - 1f) * effectiveWeight);
                }
            }

            Transform midLocal = hierarchy.GetBoneLocalTransform(MidBoneIndex);
            midLocal.Position = midRestLocal.Position * stretchRatio;
            hierarchy.SetBoneLocalTransform(MidBoneIndex, midLocal);

            Transform tipLocal = hierarchy.GetBoneLocalTransform(TipBoneIndex);
            tipLocal.Position = tipRestLocal.Position * stretchRatio;
            hierarchy.SetBoneLocalTransform(TipBoneIndex, tipLocal);
        }

        WriteStretchRatio(hierarchy, stretchRatio);

        rootGlobal = hierarchy.GetBoneGlobalTransform(RootBoneIndex);
        Transform midGlobal = hierarchy.GetBoneGlobalTransform(MidBoneIndex);
        Transform tipGlobal = hierarchy.GetBoneGlobalTransform(TipBoneIndex);

        // The analytic solver clamps away from full extension. Avoid introducing a
        // bend when the effector is already exactly at a straight bind-pose tip.
        Vector3 upper = (midGlobal.Position - rootGlobal.Position).NormalizeSafe();
        Vector3 lower = (tipGlobal.Position - midGlobal.Position).NormalizeSafe();
        if (tipGlobal.Position != targetGlobal.Position || Vector3.Dot(upper, lower) < 1f - 1e-6f)
        {
            TwoBoneIKSolver.Solve(
                rootGlobal.Position,
                midGlobal.Position,
                tipGlobal.Position,
                targetGlobal.Position,
                poleGlobal.Position,
                effectiveWeight,
                out Quaternion rootDeltaRot,
                out Quaternion midDeltaRot);

            Quaternion newRootGlobalRot = RigTransformMath.NormalizeOrIdentity(rootDeltaRot * rootGlobal.Rotation);
            hierarchy.SetBoneGlobalTransform(RootBoneIndex, new Transform(rootGlobal.Position, newRootGlobalRot, rootGlobal.Scale));

            Transform updatedMidGlobal = hierarchy.GetBoneGlobalTransform(MidBoneIndex);
            Quaternion midAfterRoot = RigTransformMath.NormalizeOrIdentity(rootDeltaRot * midGlobal.Rotation);
            Quaternion newMidGlobalRot = RigTransformMath.NormalizeOrIdentity(midDeltaRot * midAfterRoot);
            hierarchy.SetBoneGlobalTransform(MidBoneIndex, new Transform(updatedMidGlobal.Position, newMidGlobalRot, updatedMidGlobal.Scale));
        }

        if (MatchEffectorRotation)
        {
            Transform updatedTipGlobal = hierarchy.GetBoneGlobalTransform(TipBoneIndex);
            Quaternion blendedTipRot = RigTransformMath.NormalizeOrIdentity(
                Quaternion.Slerp(updatedTipGlobal.Rotation, targetGlobal.Rotation, effectiveWeight));
            hierarchy.SetBoneGlobalTransform(TipBoneIndex, new Transform(updatedTipGlobal.Position, blendedTipRot, updatedTipGlobal.Scale));
        }
    }

    private void WriteStretchRatio(RigHierarchy hierarchy, float ratio)
    {
        if (!string.IsNullOrEmpty(StretchRatioOutputCurveName))
        {
            hierarchy.SetCurve(StretchRatioOutputCurveName, ratio);
        }
    }
}
