using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Animation.Rigging.Nodes;

/// <summary>
/// Iterative multi-effector full-body inverse kinematics solver supporting simultaneous hand, foot, pelvis,
/// head, and tail effectors with per-bone stiffness and optional root pinning at zero steady-state allocations.
/// </summary>
public sealed class FullBodyIKNode : IRigNode
{
    private const float MinBoneLength = 1e-5f;

    private readonly FullBodyIKEffector[] _effectors;
    private float[] _stiffness = [];
    private Vector3[] _positions = [];
    private Vector3[] _initialPositions = [];
    private float[] _boneLengths = [];
    private int[] _parentIndices = [];
    private Vector3[] _parentAccum = [];
    private float[] _parentWeightAccum = [];
    private int[] _primaryChild = [];
    private int[] _childCount = [];
    private Vector3[] _effectorTargets = [];
    private float[] _effectorPosWeights = [];
    private bool[] _hasEffector = [];
    private int _allocatedBoneCount;

    /// <summary>
    /// Initializes a new <see cref="FullBodyIKNode"/> with the specified effectors.
    /// </summary>
    /// <param name="name">The node name.</param>
    /// <param name="effectors">The simultaneous effectors solved by this node.</param>
    /// <param name="boneCount">Optional initial bone count to preallocate working buffers immediately.</param>
    public FullBodyIKNode(string name, ReadOnlySpan<FullBodyIKEffector> effectors, int boneCount = 0)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Node name must not be empty.", nameof(name));
        }

        Name = name;
        _effectors = effectors.ToArray();
        if (boneCount > 0)
        {
            EnsureCapacity(boneCount);
        }
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the root bone index used when <see cref="PinRoot"/> is enabled.</summary>
    public int RootBoneIndex { get; set; }

    /// <summary>Gets or sets a value indicating whether <see cref="RootBoneIndex"/> stays pinned to its input position.</summary>
    public bool PinRoot { get; set; }

    /// <summary>Gets or sets the maximum number of position-based solver iterations per evaluation.</summary>
    public int Iterations { get; set; } = 12;

    /// <summary>Gets or sets the positional convergence tolerance in meters.</summary>
    public float Tolerance { get; set; } = 1e-4f;

    /// <summary>Gets or sets the global blend weight in <c>[0, 1]</c>.</summary>
    public float Weight { get; set; } = 1f;

    /// <summary>Gets a read-only view of the configured effectors.</summary>
    public ReadOnlySpan<FullBodyIKEffector> Effectors => _effectors;

    /// <summary>
    /// Sets the stiffness factor in <c>[0, 1]</c> for <paramref name="boneIndex"/>
    /// (<c>0</c> = fully free, <c>1</c> = maximally resists displacement from its input pose).
    /// </summary>
    /// <param name="boneIndex">The bone index.</param>
    /// <param name="stiffness">Stiffness factor in <c>[0, 1]</c>.</param>
    public void SetBoneStiffness(int boneIndex, float stiffness)
    {
        if (boneIndex < 0)
        {
            return;
        }

        if (boneIndex >= _allocatedBoneCount)
        {
            EnsureCapacity(boneIndex + 1);
        }

        _stiffness[boneIndex] = System.Math.Clamp(stiffness, 0f, 1f);
    }

    /// <inheritdoc />
    public void Evaluate(RigEvaluationContext context)
    {
        RigHierarchy hierarchy = context.Hierarchy;
        int boneCount = hierarchy.BoneCount;
        float weight = System.Math.Clamp(Weight, 0f, 1f);
        if (boneCount == 0 || _effectors.Length == 0 || weight <= 0f || !float.IsFinite(weight))
        {
            return;
        }

        EnsureCapacity(boneCount);

        for (int i = 0; i < boneCount; i++)
        {
            Vector3 globalPos = hierarchy.GetBoneGlobalTransform(i).Position;
            _positions[i] = globalPos;
            _initialPositions[i] = globalPos;
            _parentIndices[i] = hierarchy.GetBoneParentIndex(i);
            _primaryChild[i] = -1;
            _childCount[i] = 0;
            _hasEffector[i] = false;
            _effectorPosWeights[i] = 0f;
        }

        for (int i = 0; i < boneCount; i++)
        {
            int p = _parentIndices[i];
            if ((uint)p < (uint)boneCount)
            {
                _boneLengths[i] = Vector3.Distance(_initialPositions[p], _initialPositions[i]);
                if (_boneLengths[i] > MinBoneLength)
                {
                    _childCount[p]++;
                    if (_primaryChild[p] < 0)
                    {
                        _primaryChild[p] = i;
                    }
                }
            }
            else
            {
                _boneLengths[i] = 0f;
            }
        }

        for (int e = 0; e < _effectors.Length; e++)
        {
            FullBodyIKEffector eff = _effectors[e];
            if ((uint)eff.BoneIndex >= (uint)boneCount)
            {
                continue;
            }

            float posW = System.Math.Clamp(eff.PositionWeight, 0f, 1f);
            if (posW <= 0f)
            {
                continue;
            }

            _hasEffector[eff.BoneIndex] = true;
            _effectorTargets[eff.BoneIndex] = hierarchy.GetGlobalTransform(eff.TargetControl).Position;
            _effectorPosWeights[eff.BoneIndex] = posW;
        }

        int maxIter = System.Math.Max(1, Iterations);
        float tolSq = MathF.Max(0f, Tolerance) * MathF.Max(0f, Tolerance);
        int rootIndex = (uint)RootBoneIndex < (uint)boneCount ? RootBoneIndex : 0;

        for (int iter = 0; iter < maxIter; iter++)
        {
            // 1. Pull effectors toward their targets.
            for (int e = 0; e < _effectors.Length; e++)
            {
                int b = _effectors[e].BoneIndex;
                if ((uint)b < (uint)boneCount && _hasEffector[b])
                {
                    _positions[b] = Vector3.Lerp(_positions[b], _effectorTargets[b], _effectorPosWeights[b]);
                }
            }

            // 2. Backward pass (leaves -> root): finalize each joint from its children, then propagate to parent.
            Array.Clear(_parentAccum, 0, boneCount);
            Array.Clear(_parentWeightAccum, 0, boneCount);

            for (int i = boneCount - 1; i >= 0; i--)
            {
                if (_parentWeightAccum[i] > 0f)
                {
                    Vector3 centroid = _parentAccum[i] / _parentWeightAccum[i];
                    float mobility = 1f - _stiffness[i];
                    if (_hasEffector[i])
                    {
                        centroid = Vector3.Lerp(centroid, _effectorTargets[i], _effectorPosWeights[i]);
                    }

                    _positions[i] = Vector3.Lerp(_positions[i], centroid, mobility);
                }

                int p = _parentIndices[i];
                if ((uint)p >= (uint)boneCount)
                {
                    continue;
                }

                float len = _boneLengths[i];
                if (len <= MinBoneLength)
                {
                    continue;
                }

                Vector3 desiredParent;
                if (_childCount[p] > 1)
                {
                    // Preserve rigid attachment offset from branching hub (e.g. Chest -> Shoulders, Pelvis -> Hips).
                    desiredParent = _positions[i] - (_initialPositions[i] - _initialPositions[p]);
                }
                else
                {
                    Vector3 diff = _positions[p] - _positions[i];
                    float dist = diff.Length();
                    desiredParent = dist > MinBoneLength
                        ? _positions[i] + (diff * (len / dist))
                        : _positions[p];
                }

                float childInfluence = 1f - (_stiffness[i] * 0.5f);
                _parentAccum[p] += desiredParent * childInfluence;
                _parentWeightAccum[p] += childInfluence;
            }

            // 3. Pin root if requested.
            if (PinRoot)
            {
                _positions[rootIndex] = _initialPositions[rootIndex];
            }

            // 4. Forward pass (root -> leaves): enforce bone lengths (or rigid hub offsets) from parent to child.
            for (int i = 0; i < boneCount; i++)
            {
                int p = _parentIndices[i];
                if ((uint)p >= (uint)boneCount)
                {
                    continue;
                }

                float len = _boneLengths[i];
                if (len <= MinBoneLength)
                {
                    _positions[i] = _positions[p];
                    continue;
                }

                if (_childCount[p] > 1)
                {
                    _positions[i] = _positions[p] + (_initialPositions[i] - _initialPositions[p]);
                    continue;
                }

                Vector3 dir = _positions[i] - _positions[p];
                float dist = dir.Length();
                Vector3 projected = dist > MinBoneLength
                    ? _positions[p] + (dir * (len / dist))
                    : _positions[p] + (_initialPositions[i] - _initialPositions[p]);

                float stiff = _stiffness[i];
                if (stiff > 0f)
                {
                    Vector3 restOffset = _initialPositions[i] - _initialPositions[p];
                    Vector3 stiffTarget = _positions[p] + restOffset;
                    Vector3 blended = Vector3.Lerp(projected, stiffTarget, stiff * 0.25f);
                    Vector3 bDir = blended - _positions[p];
                    float bDist = bDir.Length();
                    projected = bDist > MinBoneLength ? _positions[p] + (bDir * (len / bDist)) : projected;
                }

                _positions[i] = projected;
            }

            // 5. Check convergence across effectors.
            float maxErrSq = 0f;
            for (int e = 0; e < _effectors.Length; e++)
            {
                int b = _effectors[e].BoneIndex;
                if ((uint)b < (uint)boneCount && _hasEffector[b])
                {
                    float errSq = Vector3.DistanceSquared(_positions[b], _effectorTargets[b]);
                    if (errSq > maxErrSq)
                    {
                        maxErrSq = errSq;
                    }
                }
            }

            if (maxErrSq <= tolSq)
            {
                break;
            }
        }

        // Convert solved joint positions back into hierarchy transforms (root -> leaves).
        if (!PinRoot)
        {
            Transform rootGlobal = hierarchy.GetBoneGlobalTransform(rootIndex);
            Vector3 blendedRootPos = Vector3.Lerp(_initialPositions[rootIndex], _positions[rootIndex], weight);
            hierarchy.SetBoneGlobalTransform(rootIndex, new Transform(blendedRootPos, rootGlobal.Rotation, rootGlobal.Scale));
        }

        for (int i = 0; i < boneCount; i++)
        {
            if (_childCount[i] != 1)
            {
                continue;
            }

            int child = _primaryChild[i];
            if ((uint)child >= (uint)boneCount)
            {
                continue;
            }

            Transform parentGlobal = hierarchy.GetBoneGlobalTransform(i);
            Vector3 currentChildPos = hierarchy.GetBoneGlobalTransform(child).Position;
            Vector3 currentDir = currentChildPos - parentGlobal.Position;
            Vector3 targetDir = _positions[child] - parentGlobal.Position;

            if (currentDir.LengthSquared() <= MinBoneLength * MinBoneLength ||
                targetDir.LengthSquared() <= MinBoneLength * MinBoneLength)
            {
                continue;
            }

            Quaternion delta = QuaternionMathExtensions.FromToRotation(currentDir, targetDir);
            if (weight < 1f)
            {
                delta = RigTransformMath.NormalizeOrIdentity(Quaternion.Slerp(Quaternion.Identity, delta, weight));
            }

            Quaternion newGlobalRot = RigTransformMath.NormalizeOrIdentity(delta * parentGlobal.Rotation);
            hierarchy.SetBoneGlobalTransform(i, new Transform(parentGlobal.Position, newGlobalRot, parentGlobal.Scale));
        }

        // Apply optional effector rotation matching.
        for (int e = 0; e < _effectors.Length; e++)
        {
            FullBodyIKEffector eff = _effectors[e];
            float rotW = System.Math.Clamp(eff.RotationWeight, 0f, 1f) * weight;
            if ((uint)eff.BoneIndex >= (uint)boneCount || rotW <= 0f)
            {
                continue;
            }

            Transform boneGlobal = hierarchy.GetBoneGlobalTransform(eff.BoneIndex);
            Transform targetGlobal = hierarchy.GetGlobalTransform(eff.TargetControl);
            Quaternion blendedRot = RigTransformMath.NormalizeOrIdentity(
                Quaternion.Slerp(boneGlobal.Rotation, targetGlobal.Rotation, rotW));
            hierarchy.SetBoneGlobalTransform(eff.BoneIndex, new Transform(boneGlobal.Position, blendedRot, boneGlobal.Scale));
        }
    }

    private void EnsureCapacity(int boneCount)
    {
        if (boneCount <= _allocatedBoneCount)
        {
            return;
        }

        float[] oldStiffness = _stiffness;
        _stiffness = new float[boneCount];
        if (oldStiffness.Length > 0)
        {
            Array.Copy(oldStiffness, _stiffness, System.Math.Min(oldStiffness.Length, boneCount));
        }

        _positions = new Vector3[boneCount];
        _initialPositions = new Vector3[boneCount];
        _boneLengths = new float[boneCount];
        _parentIndices = new int[boneCount];
        _parentAccum = new Vector3[boneCount];
        _parentWeightAccum = new float[boneCount];
        _primaryChild = new int[boneCount];
        _childCount = new int[boneCount];
        _effectorTargets = new Vector3[boneCount];
        _effectorPosWeights = new float[boneCount];
        _hasEffector = new bool[boneCount];
        _allocatedBoneCount = boneCount;
    }
}
