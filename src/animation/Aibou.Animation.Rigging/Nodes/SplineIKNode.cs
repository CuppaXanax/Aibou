using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Animation.Rigging.Nodes;

/// <summary>
/// Fits an arbitrary N-bone chain along a <see cref="SplineIKCurveKind.CatmullRom"/> or
/// <see cref="SplineIKCurveKind.CubicBezier"/> spline defined by control transforms, with smooth twist
/// distribution from start to end control and optional stretch at zero steady-state allocations.
/// </summary>
public sealed class SplineIKNode : IRigNode
{
    private const int SampleCount = 64;
    private const float MinLength = 1e-5f;

    private readonly int[] _boneIndices;
    private readonly RigElementKey[] _controlKeys;
    private readonly Vector3[] _controlPositions;
    private readonly Vector3[] _samplePoints;
    private readonly float[] _cumulativeLengths;
    private readonly Vector3[] _solvedPositions;
    private readonly float[] _restCumulativeLengths;
    private Transform[]? _bindBones;
    private Transform[]? _bindControls;

    /// <summary>
    /// Initializes a new <see cref="SplineIKNode"/>.
    /// </summary>
    /// <param name="name">The node name.</param>
    /// <param name="boneIndices">Ordered bone indices from chain start to chain tip (at least 2 bones).</param>
    /// <param name="controlKeys">Control keys defining the spline (at least 2 controls).</param>
    public SplineIKNode(string name, ReadOnlySpan<int> boneIndices, ReadOnlySpan<RigElementKey> controlKeys)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Node name must not be empty.", nameof(name));
        }

        if (boneIndices.Length < 2)
        {
            throw new ArgumentException("SplineIKNode requires at least two bones.", nameof(boneIndices));
        }

        if (controlKeys.Length < 2)
        {
            throw new ArgumentException("SplineIKNode requires at least two controls.", nameof(controlKeys));
        }

        Name = name;
        _boneIndices = boneIndices.ToArray();
        _controlKeys = controlKeys.ToArray();
        _controlPositions = new Vector3[_controlKeys.Length];
        _samplePoints = new Vector3[SampleCount];
        _cumulativeLengths = new float[SampleCount];
        _solvedPositions = new Vector3[_boneIndices.Length];
        _restCumulativeLengths = new float[_boneIndices.Length];
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the spline formulation.</summary>
    public SplineIKCurveKind CurveKind { get; set; } = SplineIKCurveKind.CatmullRom;

    /// <summary>Gets or sets a value indicating whether bones stretch to span the full spline arc length.</summary>
    public bool AllowStretch { get; set; }

    /// <summary>Gets or sets the blend weight in <c>[0, 1]</c>.</summary>
    public float Weight { get; set; } = 1f;

    /// <summary>Gets or sets the local bone axis aligned to the spline tangent.</summary>
    public Vector3 BoneForwardAxis { get; set; } = Vector3.UnitY;

    /// <summary>Gets or sets the world up reference axis used for frame construction.</summary>
    public Vector3 WorldUpAxis { get; set; } = Vector3.UnitZ;

    /// <summary>
    /// Gets or sets an optional output curve name that receives the spline stretch ratio
    /// (<c>splineLength / restChainLength</c>) for driving downstream <see cref="SquashStretchNode"/> nodes.
    /// </summary>
    public string? StretchRatioOutputCurveName { get; set; }

    internal void CaptureBindFrames(RigHierarchy hierarchy)
    {
        _bindBones = Array.ConvertAll(_boneIndices, hierarchy.GetBoneGlobalTransform);
        _bindControls = Array.ConvertAll(_controlKeys, hierarchy.GetGlobalTransform);
    }

    /// <inheritdoc />
    public void Evaluate(RigEvaluationContext context)
    {
        RigHierarchy hierarchy = context.Hierarchy;
        float weight = System.Math.Clamp(Weight, 0f, 1f);
        if (weight <= 0f || !float.IsFinite(weight))
        {
            return;
        }

        int boneCount = hierarchy.BoneCount;
        int chainLen = _boneIndices.Length;
        for (int i = 0; i < chainLen; i++)
        {
            if ((uint)_boneIndices[i] >= (uint)boneCount)
            {
                return;
            }
        }

        // Gather control positions and start/end rotations.
        bool changed = false;
        for (int i = 0; i < _controlKeys.Length; i++)
        {
            Transform control = hierarchy.GetGlobalTransform(_controlKeys[i]);
            _controlPositions[i] = control.Position;
            if (_bindControls is not null && (control.Position != _bindControls[i].Position ||
                control.Rotation != _bindControls[i].Rotation))
            {
                changed = true;
            }
        }

        if (_bindControls is not null && !changed)
        {
            // A sparse control spline is only an approximation of a curved bind chain.
            // Restore the exact bind frames after the last edited control is reset.
            for (int i = 0; i < chainLen; i++)
            {
                Transform bind = _bindBones![i];
                hierarchy.SetBoneGlobalTransform(_boneIndices[i], weight >= 1f
                    ? bind
                    : RigTransformMath.Lerp(hierarchy.GetBoneGlobalTransform(_boneIndices[i]), bind, weight));
            }

            if (!string.IsNullOrEmpty(StretchRatioOutputCurveName))
            {
                hierarchy.SetCurve(StretchRatioOutputCurveName, 1f);
            }

            return;
        }

        Quaternion startCtrlRot = hierarchy.GetGlobalTransform(_controlKeys[0]).Rotation;
        Quaternion endCtrlRot = hierarchy.GetGlobalTransform(_controlKeys[^1]).Rotation;

        // Compute rest cumulative lengths from initial local positions.
        _restCumulativeLengths[0] = 0f;
        for (int i = 1; i < chainLen; i++)
        {
            float segLen = hierarchy.GetBoneInitialLocalTransform(_boneIndices[i]).Position.Length();
            if (_bindBones is not null)
            {
                segLen = Vector3.Distance(_bindBones[i - 1].Position, _bindBones[i].Position);
            }

            if (segLen <= MinLength)
            {
                segLen = Vector3.Distance(
                    hierarchy.GetBoneGlobalTransform(_boneIndices[i - 1]).Position,
                    hierarchy.GetBoneGlobalTransform(_boneIndices[i]).Position);
            }

            _restCumulativeLengths[i] = _restCumulativeLengths[i - 1] + segLen;
        }

        float totalRestLen = _restCumulativeLengths[chainLen - 1];

        // Sample spline and build arc-length LUT.
        _cumulativeLengths[0] = 0f;
        for (int s = 0; s < SampleCount; s++)
        {
            float u = s / (float)(SampleCount - 1);
            _samplePoints[s] = EvaluateCurve(u);
            if (s > 0)
            {
                _cumulativeLengths[s] = _cumulativeLengths[s - 1] + Vector3.Distance(_samplePoints[s - 1], _samplePoints[s]);
            }
        }

        float totalSplineLen = _cumulativeLengths[SampleCount - 1];
        float stretchRatio = totalRestLen > MinLength ? totalSplineLen / totalRestLen : 1f;
        if (!string.IsNullOrEmpty(StretchRatioOutputCurveName))
        {
            hierarchy.SetCurve(StretchRatioOutputCurveName, stretchRatio);
        }

        // Place each bone along the arc-length parameterized spline.
        for (int i = 0; i < chainLen; i++)
        {
            float targetArcLen;
            if (AllowStretch && totalRestLen > MinLength)
            {
                targetArcLen = (_restCumulativeLengths[i] / totalRestLen) * totalSplineLen;
            }
            else if (totalRestLen > MinLength)
            {
                targetArcLen = MathF.Min(_restCumulativeLengths[i], totalSplineLen);
            }
            else
            {
                targetArcLen = (i / (float)(chainLen - 1)) * totalSplineLen;
            }

            _solvedPositions[i] = SampleByArcLength(targetArcLen);
        }

        // Compute twist angles at start and end controls around the bone forward axis.
        Vector3 localFwd = BoneForwardAxis.NormalizeSafe(Vector3.UnitY);
        float startTwist = ExtractTwistAngle(startCtrlRot, localFwd);
        float endTwist = ExtractTwistAngle(endCtrlRot, localFwd);
        if (_bindControls is not null)
        {
            startTwist = ExtractTwistAngle(startCtrlRot * Quaternion.Conjugate(_bindControls[0].Rotation), BindDirection(0));
            endTwist = ExtractTwistAngle(endCtrlRot * Quaternion.Conjugate(_bindControls[^1].Rotation), BindDirection(chainLen - 1));
        }

        // Apply solved positions and twisted orientations from chain root to tip.
        for (int i = 0; i < chainLen; i++)
        {
            int boneIdx = _boneIndices[i];
            Transform currentGlobal = hierarchy.GetBoneGlobalTransform(boneIdx);

            Vector3 tangent;
            if (i < chainLen - 1)
            {
                tangent = _solvedPositions[i + 1] - _solvedPositions[i];
            }
            else
            {
                tangent = _solvedPositions[i] - _solvedPositions[i - 1];
            }

            if (!tangent.TryNormalize(out Vector3 dir))
            {
                dir = Vector3.Transform(localFwd, currentGlobal.Rotation).NormalizeSafe(Vector3.UnitY);
            }

            // Build base orientation aligning localFwd -> dir with stable up reference.
            Quaternion alignRot = _bindBones is null
                ? BuildAxisAlignedRotation(localFwd, dir, WorldUpAxis)
                : QuaternionMathExtensions.FromToRotation(BindDirection(i), dir) * _bindBones[i].Rotation;

            float t = i / (float)(chainLen - 1);
            float twistAngle = startTwist + ((endTwist - startTwist) * t);
            Quaternion twistRot = Quaternion.CreateFromAxisAngle(dir, twistAngle);
            Quaternion targetRot = RigTransformMath.NormalizeOrIdentity(twistRot * alignRot);

            Transform solvedGlobal = new(_solvedPositions[i], targetRot, currentGlobal.Scale);
            Transform finalGlobal = weight < 1f
                ? RigTransformMath.Lerp(currentGlobal, solvedGlobal, weight)
                : solvedGlobal;

            hierarchy.SetBoneGlobalTransform(boneIdx, finalGlobal);
        }
    }

    private Vector3 BindDirection(int index)
    {
        Transform[] bind = _bindBones!;
        int start = System.Math.Min(index, bind.Length - 2);
        return (bind[start + 1].Position - bind[start].Position).NormalizeSafe(Vector3.UnitY);
    }

    private Vector3 EvaluateCurve(float u)
    {
        float t = System.Math.Clamp(u, 0f, 1f);
        int count = _controlPositions.Length;

        if (CurveKind == SplineIKCurveKind.CubicBezier)
        {
            return EvaluateCubicBezier(t, count);
        }

        return EvaluateCatmullRom(t, count);
    }

    private Vector3 EvaluateCubicBezier(float t, int count)
    {
        if (count == 2)
        {
            return Vector3.Lerp(_controlPositions[0], _controlPositions[1], t);
        }

        if (count == 3)
        {
            float omt = 1f - t;
            return (omt * omt * _controlPositions[0])
                 + (2f * omt * t * _controlPositions[1])
                 + (t * t * _controlPositions[2]);
        }

        // Standard 4-point cubic Bezier (using first, 1/3, 2/3, last controls if more than 4).
        Vector3 p0 = _controlPositions[0];
        Vector3 p1 = _controlPositions[1];
        Vector3 p2 = _controlPositions[count - 2];
        Vector3 p3 = _controlPositions[count - 1];

        float u = 1f - t;
        float uu = u * u;
        float tt = t * t;
        return (uu * u * p0) + (3f * uu * t * p1) + (3f * u * tt * p2) + (tt * t * p3);
    }

    private Vector3 EvaluateCatmullRom(float t, int count)
    {
        if (count == 2)
        {
            return Vector3.Lerp(_controlPositions[0], _controlPositions[1], t);
        }

        int segments = count - 1;
        float scaled = t * segments;
        int seg = System.Math.Clamp((int)scaled, 0, segments - 1);
        float localT = scaled - seg;

        Vector3 p0 = _controlPositions[System.Math.Max(seg - 1, 0)];
        Vector3 p1 = _controlPositions[seg];
        Vector3 p2 = _controlPositions[System.Math.Min(seg + 1, count - 1)];
        Vector3 p3 = _controlPositions[System.Math.Min(seg + 2, count - 1)];

        float t2 = localT * localT;
        float t3 = t2 * localT;

        return 0.5f * (
            (2f * p1) +
            ((-p0 + p2) * localT) +
            (((2f * p0) - (5f * p1) + (4f * p2) - p3) * t2) +
            ((-p0 + (3f * p1) - (3f * p2) + p3) * t3));
    }

    private Vector3 SampleByArcLength(float arcLength)
    {
        if (arcLength <= 0f)
        {
            return _samplePoints[0];
        }

        float total = _cumulativeLengths[SampleCount - 1];
        if (arcLength >= total)
        {
            return _samplePoints[SampleCount - 1];
        }

        // Binary search in _cumulativeLengths.
        int lo = 0;
        int hi = SampleCount - 1;
        while (lo + 1 < hi)
        {
            int mid = (lo + hi) >> 1;
            if (_cumulativeLengths[mid] < arcLength)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        float segLen = _cumulativeLengths[hi] - _cumulativeLengths[lo];
        float alpha = segLen > MinLength ? (arcLength - _cumulativeLengths[lo]) / segLen : 0f;
        return Vector3.Lerp(_samplePoints[lo], _samplePoints[hi], alpha);
    }

    private static float ExtractTwistAngle(Quaternion rotation, Vector3 twistAxis)
    {
        rotation.DecomposeSwingTwist(twistAxis, out _, out Quaternion twist);
        Vector3 v = new(twist.X, twist.Y, twist.Z);
        float sinHalf = Vector3.Dot(v, twistAxis);
        float angle = 2f * MathF.Atan2(sinHalf, twist.W);
        if (angle > MathF.PI)
        {
            angle -= 2f * MathF.PI;
        }

        if (angle < -MathF.PI)
        {
            angle += 2f * MathF.PI;
        }

        return angle;
    }

    private static Quaternion BuildAxisAlignedRotation(Vector3 localFwd, Vector3 worldDir, Vector3 worldUp)
    {
        Quaternion baseRot = QuaternionMathExtensions.FromToRotation(localFwd, worldDir);
        Vector3 refUp = worldUp.NormalizeSafe(Vector3.UnitZ);
        Vector3 projectedRefUp = refUp.ProjectOnPlane(worldDir);
        if (!projectedRefUp.TryNormalize(out Vector3 desiredUp))
        {
            return RigTransformMath.NormalizeOrIdentity(baseRot);
        }

        // Choose a local up perpendicular to localFwd.
        Vector3 localUp = MathF.Abs(Vector3.Dot(localFwd, Vector3.UnitZ)) < 0.9f ? Vector3.UnitZ : Vector3.UnitX;
        localUp = localUp.ProjectOnPlane(localFwd).NormalizeSafe(Vector3.UnitX);
        Vector3 currentUp = Vector3.Transform(localUp, baseRot).ProjectOnPlane(worldDir);
        if (!currentUp.TryNormalize(out Vector3 curUpNorm))
        {
            return RigTransformMath.NormalizeOrIdentity(baseRot);
        }

        Quaternion rollCorrection = QuaternionMathExtensions.FromToRotation(curUpNorm, desiredUp);
        return RigTransformMath.NormalizeOrIdentity(rollCorrection * baseRot);
    }
}
