using System.Numerics;

namespace Aibou.Animation.Blending;

/// <summary>
/// Provides zero-allocation override and additive skeletal pose blending operations.
/// </summary>
public static class PoseBlender
{
    /// <summary>
    /// Blends pose <paramref name="a"/> toward pose <paramref name="b"/> by <paramref name="alpha"/>
    /// (optionally modulated per-joint by <paramref name="mask"/>) and writes the result into <paramref name="dst"/>.
    /// </summary>
    /// <param name="a">Base pose (<c>alpha == 0</c>).</param>
    /// <param name="b">Target pose (<c>alpha == 1</c>).</param>
    /// <param name="alpha">Global blend factor in <c>[0, 1]</c>.</param>
    /// <param name="dst">Destination pose receiving the blended output.</param>
    /// <param name="mask">Optional per-joint weight mask multiplying <paramref name="alpha"/>.</param>
    public static void BlendOverride(
        SkeletonPose a,
        SkeletonPose b,
        float alpha,
        SkeletonPose dst,
        BoneMask? mask = null)
    {
        float clampedAlpha = System.Math.Clamp(alpha, 0f, 1f);
        int count = System.Math.Min(dst.JointCount, System.Math.Min(a.JointCount, b.JointCount));

        Vector3[] aPos = a.LocalPositions;
        Quaternion[] aRot = a.LocalRotations;
        Vector3[] aScale = a.LocalScales;

        Vector3[] bPos = b.LocalPositions;
        Quaternion[] bRot = b.LocalRotations;
        Vector3[] bScale = b.LocalScales;

        Vector3[] dPos = dst.LocalPositions;
        Quaternion[] dRot = dst.LocalRotations;
        Vector3[] dScale = dst.LocalScales;

        ReadOnlySpan<float> maskWeights = mask is not null ? mask.Weights : ReadOnlySpan<float>.Empty;

        for (int i = 0; i < count; i++)
        {
            float w = i < maskWeights.Length ? clampedAlpha * maskWeights[i] : clampedAlpha;
            if (w <= 0f)
            {
                dPos[i] = aPos[i];
                dRot[i] = aRot[i];
                dScale[i] = aScale[i];
            }
            else if (w >= 1f)
            {
                dPos[i] = bPos[i];
                dRot[i] = bRot[i];
                dScale[i] = bScale[i];
            }
            else
            {
                dPos[i] = Vector3.Lerp(aPos[i], bPos[i], w);
                dRot[i] = SkeletonPose.NormalizeOrIdentity(Quaternion.Slerp(aRot[i], bRot[i], w));
                dScale[i] = Vector3.Lerp(aScale[i], bScale[i], w);
            }
        }
    }

    /// <summary>
    /// Applies the delta between <paramref name="additivePose"/> and <paramref name="refPose"/>
    /// onto <paramref name="basePose"/> scaled by <paramref name="weight"/> and optional <paramref name="mask"/>.
    /// </summary>
    /// <param name="basePose">Underlying base pose.</param>
    /// <param name="additivePose">Additive pose containing delta motion.</param>
    /// <param name="refPose">Reference pose subtracted from <paramref name="additivePose"/>.</param>
    /// <param name="weight">Additive blend weight in <c>[0, 1]</c>.</param>
    /// <param name="dst">Destination pose receiving the combined output.</param>
    /// <param name="mask">Optional per-joint weight mask multiplying <paramref name="weight"/>.</param>
    public static void BlendAdditive(
        SkeletonPose basePose,
        SkeletonPose additivePose,
        SkeletonPose refPose,
        float weight,
        SkeletonPose dst,
        BoneMask? mask = null)
    {
        float clampedWeight = System.Math.Clamp(weight, 0f, 1f);
        int count = System.Math.Min(
            dst.JointCount,
            System.Math.Min(basePose.JointCount, System.Math.Min(additivePose.JointCount, refPose.JointCount)));

        Vector3[] basePos = basePose.LocalPositions;
        Quaternion[] baseRot = basePose.LocalRotations;
        Vector3[] baseScale = basePose.LocalScales;

        Vector3[] addPos = additivePose.LocalPositions;
        Quaternion[] addRot = additivePose.LocalRotations;
        Vector3[] addScale = additivePose.LocalScales;

        Vector3[] refPos = refPose.LocalPositions;
        Quaternion[] refRot = refPose.LocalRotations;
        Vector3[] refScale = refPose.LocalScales;

        Vector3[] dPos = dst.LocalPositions;
        Quaternion[] dRot = dst.LocalRotations;
        Vector3[] dScale = dst.LocalScales;

        ReadOnlySpan<float> maskWeights = mask is not null ? mask.Weights : ReadOnlySpan<float>.Empty;

        for (int i = 0; i < count; i++)
        {
            float w = i < maskWeights.Length ? clampedWeight * maskWeights[i] : clampedWeight;
            if (w <= 0f)
            {
                dPos[i] = basePos[i];
                dRot[i] = baseRot[i];
                dScale[i] = baseScale[i];
                continue;
            }

            dPos[i] = basePos[i] + ((addPos[i] - refPos[i]) * w);
            dScale[i] = baseScale[i] + ((addScale[i] - refScale[i]) * w);

            Quaternion qRef = SkeletonPose.NormalizeOrIdentity(refRot[i]);
            Quaternion qAdd = SkeletonPose.NormalizeOrIdentity(addRot[i]);
            Quaternion delta = qAdd * Quaternion.Conjugate(qRef);
            if (delta.W < 0f)
            {
                delta = -delta;
            }

            Quaternion weightedDelta = Quaternion.Slerp(Quaternion.Identity, delta, w);
            dRot[i] = SkeletonPose.NormalizeOrIdentity(weightedDelta * SkeletonPose.NormalizeOrIdentity(baseRot[i]));
        }
    }
}
