using System.Numerics;
using Aibou.Animation.Blending;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Animation.Rigging;

/// <summary>
/// Stores flat, cache-friendly arrays for skeletal bones, animator controls, null helpers, and scalar curves,
/// supporting zero-allocation pose import/export and local/global transform queries during steady-state evaluation.
/// </summary>
public sealed class RigHierarchy
{
    private readonly int[] _boneParents;
    private readonly string[] _boneNames;
    private readonly Transform[] _boneInitialLocal;
    private readonly Transform[] _boneLocal;
    private readonly Transform[] _boneGlobal;
    private readonly int[] _boneEvalOrder;
    private readonly Dictionary<string, int> _boneNameToIndex;

    private RigControlDescriptor[] _controlDescriptors;
    private RigElementKey[] _controlParents;
    private Transform[] _controlLocal;
    private float[] _controlFloats;
    private bool[] _controlBools;
    private int _controlCount;
    private readonly Dictionary<string, int> _controlNameToIndex;

    private string[] _nullNames;
    private RigElementKey[] _nullParents;
    private Transform[] _nullLocal;
    private int _nullCount;
    private readonly Dictionary<string, int> _nullNameToIndex;

    private string[] _curveNames;
    private float[] _curveValues;
    private int _curveCount;
    private readonly Dictionary<string, int> _curveNameToIndex;

    /// <summary>
    /// Initializes a new <see cref="RigHierarchy"/> backed by <paramref name="skeleton"/>.
    /// </summary>
    /// <param name="skeleton">The source skeleton defining bone count, names, parent indices, and rest transforms.</param>
    public RigHierarchy(AibouSkeleton skeleton)
    {
        ArgumentNullException.ThrowIfNull(skeleton);

        Skeleton = skeleton;
        SkeletonJoint[] joints = skeleton.Joints;
        int boneCount = joints.Length;

        _boneParents = new int[boneCount];
        _boneNames = new string[boneCount];
        _boneInitialLocal = new Transform[boneCount];
        _boneLocal = new Transform[boneCount];
        _boneGlobal = new Transform[boneCount];
        _boneEvalOrder = new int[boneCount];
        _boneNameToIndex = new Dictionary<string, int>(boneCount, StringComparer.Ordinal);

        for (int i = 0; i < boneCount; i++)
        {
            SkeletonJoint joint = joints[i];
            _boneParents[i] = joint.ParentIndex;
            _boneNames[i] = joint.Name;
            Transform rest = new(
                joint.RestLocalTransform.Position,
                RigTransformMath.NormalizeOrIdentity(joint.RestLocalTransform.Rotation),
                joint.RestLocalTransform.Scale);
            _boneInitialLocal[i] = rest;
            _boneLocal[i] = rest;

            if (!string.IsNullOrEmpty(joint.Name) && !_boneNameToIndex.ContainsKey(joint.Name))
            {
                _boneNameToIndex.Add(joint.Name, i);
            }
        }

        BuildBoneEvalOrder();
        RecomputeAllBoneGlobals();

        _controlDescriptors = [];
        _controlParents = [];
        _controlLocal = [];
        _controlFloats = [];
        _controlBools = [];
        _controlNameToIndex = new Dictionary<string, int>(StringComparer.Ordinal);

        _nullNames = [];
        _nullParents = [];
        _nullLocal = [];
        _nullNameToIndex = new Dictionary<string, int>(StringComparer.Ordinal);

        _curveNames = [];
        _curveValues = [];
        _curveNameToIndex = new Dictionary<string, int>(StringComparer.Ordinal);
    }

    /// <summary>Gets the underlying skeleton asset.</summary>
    public AibouSkeleton Skeleton { get; }

    /// <summary>Gets the number of skeletal bones in the hierarchy.</summary>
    public int BoneCount => _boneLocal.Length;

    /// <summary>Gets the number of registered controls.</summary>
    public int ControlCount => _controlCount;

    /// <summary>Gets the number of registered null helper elements.</summary>
    public int NullCount => _nullCount;

    /// <summary>Gets the number of registered scalar curves.</summary>
    public int CurveCount => _curveCount;

    /// <summary>Adds a new control element described by <paramref name="descriptor"/> and returns its index.</summary>
    /// <param name="descriptor">The control descriptor.</param>
    /// <returns>The zero-based control index.</returns>
    public int AddControl(RigControlDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (string.IsNullOrWhiteSpace(descriptor.Name))
        {
            throw new ArgumentException("Control name must not be empty.", nameof(descriptor));
        }

        if (_controlNameToIndex.TryGetValue(descriptor.Name, out int existingIndex))
        {
            return existingIndex;
        }

        int index = _controlCount;
        if (index == _controlDescriptors.Length)
        {
            int newCap = index == 0 ? 16 : index * 2;
            Array.Resize(ref _controlDescriptors, newCap);
            Array.Resize(ref _controlParents, newCap);
            Array.Resize(ref _controlLocal, newCap);
            Array.Resize(ref _controlFloats, newCap);
            Array.Resize(ref _controlBools, newCap);
        }

        _controlDescriptors[index] = descriptor;
        _controlParents[index] = descriptor.ParentKey;
        _controlLocal[index] = ClampControlTransform(descriptor, descriptor.InitialTransform);
        _controlFloats[index] = RigTransformMath.ClampFinite(descriptor.InitialFloatValue, descriptor.MinFloat, descriptor.MaxFloat);
        _controlBools[index] = descriptor.InitialBoolValue;
        _controlNameToIndex.Add(descriptor.Name, index);
        _controlCount = index + 1;
        return index;
    }

    /// <summary>Adds a new null helper element and returns its index.</summary>
    /// <param name="name">The unique null name.</param>
    /// <param name="initialLocalTransform">The initial local transform.</param>
    /// <param name="parentKey">Optional parent element key.</param>
    /// <returns>The zero-based null index.</returns>
    public int AddNull(string name, Transform initialLocalTransform, RigElementKey parentKey = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Null element name must not be empty.", nameof(name));
        }

        if (_nullNameToIndex.TryGetValue(name, out int existingIndex))
        {
            return existingIndex;
        }

        int index = _nullCount;
        if (index == _nullNames.Length)
        {
            int newCap = index == 0 ? 8 : index * 2;
            Array.Resize(ref _nullNames, newCap);
            Array.Resize(ref _nullParents, newCap);
            Array.Resize(ref _nullLocal, newCap);
        }

        _nullNames[index] = name;
        _nullParents[index] = parentKey;
        _nullLocal[index] = new Transform(
            initialLocalTransform.Position,
            RigTransformMath.NormalizeOrIdentity(initialLocalTransform.Rotation),
            initialLocalTransform.Scale);
        _nullNameToIndex.Add(name, index);
        _nullCount = index + 1;
        return index;
    }

    /// <summary>Adds a named scalar curve channel and returns its index.</summary>
    /// <param name="name">The unique curve name.</param>
    /// <param name="initialValue">The initial scalar value.</param>
    /// <returns>The zero-based curve index.</returns>
    public int AddCurve(string name, float initialValue = 0f)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Curve name must not be empty.", nameof(name));
        }

        if (_curveNameToIndex.TryGetValue(name, out int existingIndex))
        {
            return existingIndex;
        }

        int index = _curveCount;
        if (index == _curveNames.Length)
        {
            int newCap = index == 0 ? 8 : index * 2;
            Array.Resize(ref _curveNames, newCap);
            Array.Resize(ref _curveValues, newCap);
        }

        _curveNames[index] = name;
        _curveValues[index] = float.IsFinite(initialValue) ? initialValue : 0f;
        _curveNameToIndex.Add(name, index);
        _curveCount = index + 1;
        return index;
    }

    /// <summary>Attempts to find the zero-based index of <paramref name="key"/> within its element category.</summary>
    /// <param name="key">The element key to resolve.</param>
    /// <param name="index">The resolved index when found, or <c>-1</c>.</param>
    /// <returns><see langword="true"/> when the element exists.</returns>
    public bool TryFindIndex(RigElementKey key, out int index)
    {
        if (!key.IsValid)
        {
            index = -1;
            return false;
        }

        return key.Kind switch
        {
            RigElementKind.Bone => _boneNameToIndex.TryGetValue(key.Name, out index),
            RigElementKind.Control => _controlNameToIndex.TryGetValue(key.Name, out index),
            RigElementKind.Null => _nullNameToIndex.TryGetValue(key.Name, out index),
            RigElementKind.Curve => _curveNameToIndex.TryGetValue(key.Name, out index),
            _ => Fail(out index),
        };

        static bool Fail(out int i)
        {
            i = -1;
            return false;
        }
    }

    /// <summary>Attempts to find a bone index by name.</summary>
    /// <param name="boneName">The bone name.</param>
    /// <param name="boneIndex">The bone index if found, otherwise <c>-1</c>.</param>
    /// <returns><see langword="true"/> if a bone with the specified name exists.</returns>
    public bool TryFindBoneIndex(string boneName, out int boneIndex)
    {
        if (string.IsNullOrEmpty(boneName))
        {
            boneIndex = -1;
            return false;
        }

        return _boneNameToIndex.TryGetValue(boneName, out boneIndex);
    }

    /// <summary>Gets the parent bone index for <paramref name="boneIndex"/>, or <c>-1</c> for root bones.</summary>
    /// <param name="boneIndex">The zero-based bone index.</param>
    /// <returns>The parent bone index or <c>-1</c>.</returns>
    public int GetBoneParentIndex(int boneIndex) =>
        (uint)boneIndex < (uint)_boneParents.Length ? _boneParents[boneIndex] : -1;

    /// <summary>Gets the name of the bone at <paramref name="boneIndex"/>.</summary>
    /// <param name="boneIndex">The zero-based bone index.</param>
    /// <returns>The bone name.</returns>
    public string GetBoneName(int boneIndex) =>
        (uint)boneIndex < (uint)_boneNames.Length ? _boneNames[boneIndex] : string.Empty;

    /// <summary>Gets the initial rest local transform of the bone at <paramref name="boneIndex"/>.</summary>
    /// <param name="boneIndex">The zero-based bone index.</param>
    /// <returns>The rest local transform.</returns>
    public Transform GetBoneInitialLocalTransform(int boneIndex) =>
        (uint)boneIndex < (uint)_boneInitialLocal.Length ? _boneInitialLocal[boneIndex] : Transform.Identity;

    /// <summary>Gets the current local transform of the bone at <paramref name="boneIndex"/>.</summary>
    /// <param name="boneIndex">The zero-based bone index.</param>
    /// <returns>The local transform.</returns>
    public Transform GetBoneLocalTransform(int boneIndex) =>
        (uint)boneIndex < (uint)_boneLocal.Length ? _boneLocal[boneIndex] : Transform.Identity;

    /// <summary>Sets the local transform of the bone at <paramref name="boneIndex"/> and updates global transforms.</summary>
    /// <param name="boneIndex">The zero-based bone index.</param>
    /// <param name="localTransform">The new local transform.</param>
    public void SetBoneLocalTransform(int boneIndex, Transform localTransform)
    {
        if ((uint)boneIndex >= (uint)_boneLocal.Length)
        {
            return;
        }

        _boneLocal[boneIndex] = new Transform(
            localTransform.Position,
            RigTransformMath.NormalizeOrIdentity(localTransform.Rotation),
            localTransform.Scale);
        RecomputeAllBoneGlobals();
    }

    /// <summary>Gets the current model-space global transform of the bone at <paramref name="boneIndex"/>.</summary>
    /// <param name="boneIndex">The zero-based bone index.</param>
    /// <returns>The global transform.</returns>
    public Transform GetBoneGlobalTransform(int boneIndex) =>
        (uint)boneIndex < (uint)_boneGlobal.Length ? _boneGlobal[boneIndex] : Transform.Identity;

    /// <summary>
    /// Sets the model-space global transform of the bone at <paramref name="boneIndex"/>, converting it into local space
    /// relative to its parent bone and propagating to descendants.
    /// </summary>
    /// <param name="boneIndex">The zero-based bone index.</param>
    /// <param name="globalTransform">The desired global transform.</param>
    public void SetBoneGlobalTransform(int boneIndex, Transform globalTransform)
    {
        if ((uint)boneIndex >= (uint)_boneLocal.Length)
        {
            return;
        }

        Transform normalizedGlobal = new(
            globalTransform.Position,
            RigTransformMath.NormalizeOrIdentity(globalTransform.Rotation),
            globalTransform.Scale);

        int parent = _boneParents[boneIndex];
        if ((uint)parent < (uint)_boneGlobal.Length)
        {
            _boneLocal[boneIndex] = RigTransformMath.InverseCompose(_boneGlobal[parent], normalizedGlobal);
        }
        else
        {
            _boneLocal[boneIndex] = normalizedGlobal;
        }

        RecomputeAllBoneGlobals();
    }

    /// <summary>Gets the descriptor for the control at <paramref name="controlIndex"/>.</summary>
    /// <param name="controlIndex">The zero-based control index.</param>
    /// <returns>The control descriptor.</returns>
    public RigControlDescriptor GetControlDescriptor(int controlIndex)
    {
        if ((uint)controlIndex >= (uint)_controlCount)
        {
            throw new ArgumentOutOfRangeException(nameof(controlIndex));
        }

        return _controlDescriptors[controlIndex];
    }

    /// <summary>Gets the local transform of the element identified by <paramref name="key"/>.</summary>
    /// <param name="key">The element key.</param>
    /// <returns>The local transform, or <see cref="Transform.Identity"/> when not found.</returns>
    public Transform GetLocalTransform(RigElementKey key)
    {
        if (!TryFindIndex(key, out int index))
        {
            return Transform.Identity;
        }

        return key.Kind switch
        {
            RigElementKind.Bone => _boneLocal[index],
            RigElementKind.Control => _controlLocal[index],
            RigElementKind.Null => _nullLocal[index],
            _ => Transform.Identity,
        };
    }

    /// <summary>Sets the local transform of the element identified by <paramref name="key"/>.</summary>
    /// <param name="key">The element key.</param>
    /// <param name="localTransform">The new local transform.</param>
    public void SetLocalTransform(RigElementKey key, Transform localTransform)
    {
        if (!TryFindIndex(key, out int index))
        {
            return;
        }

        switch (key.Kind)
        {
            case RigElementKind.Bone:
                SetBoneLocalTransform(index, localTransform);
                break;

            case RigElementKind.Control:
                _controlLocal[index] = ClampControlTransform(_controlDescriptors[index], localTransform);
                break;

            case RigElementKind.Null:
                _nullLocal[index] = new Transform(
                    localTransform.Position,
                    RigTransformMath.NormalizeOrIdentity(localTransform.Rotation),
                    localTransform.Scale);
                break;
        }
    }

    /// <summary>Gets the model-space global transform of the element identified by <paramref name="key"/>.</summary>
    /// <param name="key">The element key.</param>
    /// <returns>The global transform, or <see cref="Transform.Identity"/> when not found.</returns>
    public Transform GetGlobalTransform(RigElementKey key) => GetGlobalTransformInternal(key, 0);

    /// <summary>Sets the model-space global transform of the element identified by <paramref name="key"/>.</summary>
    /// <param name="key">The element key.</param>
    /// <param name="globalTransform">The desired global transform.</param>
    public void SetGlobalTransform(RigElementKey key, Transform globalTransform)
    {
        if (!TryFindIndex(key, out int index))
        {
            return;
        }

        switch (key.Kind)
        {
            case RigElementKind.Bone:
                SetBoneGlobalTransform(index, globalTransform);
                break;

            case RigElementKind.Control:
                {
                    RigElementKey parentKey = _controlParents[index];
                    Transform local = parentKey.IsValid
                        ? RigTransformMath.InverseCompose(GetGlobalTransformInternal(parentKey, 0), globalTransform)
                        : globalTransform;
                    _controlLocal[index] = ClampControlTransform(_controlDescriptors[index], local);
                    break;
                }

            case RigElementKind.Null:
                {
                    RigElementKey parentKey = _nullParents[index];
                    Transform local = parentKey.IsValid
                        ? RigTransformMath.InverseCompose(GetGlobalTransformInternal(parentKey, 0), globalTransform)
                        : globalTransform;
                    _nullLocal[index] = new Transform(
                        local.Position,
                        RigTransformMath.NormalizeOrIdentity(local.Rotation),
                        local.Scale);
                    break;
                }
        }
    }

    /// <summary>Gets the scalar value of a <see cref="RigControlType.Float"/> control.</summary>
    /// <param name="controlName">The control name.</param>
    /// <returns>The control float value, or <c>0f</c> if not found.</returns>
    public float GetControlFloat(string controlName) =>
        !string.IsNullOrEmpty(controlName) && _controlNameToIndex.TryGetValue(controlName, out int index)
            ? _controlFloats[index]
            : 0f;

    /// <summary>Sets the scalar value of a <see cref="RigControlType.Float"/> control, clamping to its descriptor limits.</summary>
    /// <param name="controlName">The control name.</param>
    /// <param name="value">The desired float value.</param>
    public void SetControlFloat(string controlName, float value)
    {
        if (string.IsNullOrEmpty(controlName) || !_controlNameToIndex.TryGetValue(controlName, out int index))
        {
            return;
        }

        RigControlDescriptor desc = _controlDescriptors[index];
        _controlFloats[index] = RigTransformMath.ClampFinite(value, desc.MinFloat, desc.MaxFloat);
    }

    /// <summary>Gets the boolean value of a <see cref="RigControlType.Bool"/> control.</summary>
    /// <param name="controlName">The control name.</param>
    /// <returns>The control boolean value, or <see langword="false"/> if not found.</returns>
    public bool GetControlBool(string controlName) =>
        !string.IsNullOrEmpty(controlName) && _controlNameToIndex.TryGetValue(controlName, out int index) && _controlBools[index];

    /// <summary>Sets the boolean value of a <see cref="RigControlType.Bool"/> control.</summary>
    /// <param name="controlName">The control name.</param>
    /// <param name="value">The desired boolean value.</param>
    public void SetControlBool(string controlName, bool value)
    {
        if (string.IsNullOrEmpty(controlName) || !_controlNameToIndex.TryGetValue(controlName, out int index))
        {
            return;
        }

        _controlBools[index] = value;
    }

    /// <summary>Gets the current scalar value of a named curve.</summary>
    /// <param name="curveName">The curve name.</param>
    /// <returns>The curve value, or <c>0f</c> if not found.</returns>
    public float GetCurve(string curveName) =>
        !string.IsNullOrEmpty(curveName) && _curveNameToIndex.TryGetValue(curveName, out int index)
            ? _curveValues[index]
            : 0f;

    /// <summary>Attempts to read a scalar value from a curve or float control with the given name.</summary>
    /// <param name="name">The curve or float control name.</param>
    /// <param name="value">The resolved scalar value when found.</param>
    /// <returns><see langword="true"/> when a matching curve or float control exists.</returns>
    public bool TryGetScalar(string name, out float value)
    {
        if (!string.IsNullOrEmpty(name))
        {
            if (_curveNameToIndex.TryGetValue(name, out int curveIndex))
            {
                value = _curveValues[curveIndex];
                return true;
            }

            if (_controlNameToIndex.TryGetValue(name, out int controlIndex))
            {
                value = _controlFloats[controlIndex];
                return true;
            }
        }

        value = 0f;
        return false;
    }

    /// <summary>Sets the scalar value of an existing named curve.</summary>
    /// <param name="curveName">The curve name.</param>
    /// <param name="value">The new scalar value.</param>
    public void SetCurve(string curveName, float value)
    {
        if (string.IsNullOrEmpty(curveName) || !_curveNameToIndex.TryGetValue(curveName, out int index))
        {
            return;
        }

        _curveValues[index] = float.IsFinite(value) ? value : 0f;
    }

    /// <summary>Resets all skeletal bones to their initial rest transforms.</summary>
    public void ResetBonesToInitialPose()
    {
        Array.Copy(_boneInitialLocal, _boneLocal, _boneInitialLocal.Length);
        RecomputeAllBoneGlobals();
    }

    /// <summary>
    /// Imports local bone transforms from <paramref name="pose"/> into the rig hierarchy without allocating.
    /// </summary>
    /// <param name="pose">The source skeleton pose.</param>
    public void ImportFromPose(SkeletonPose pose)
    {
        ArgumentNullException.ThrowIfNull(pose);

        int count = System.Math.Min(_boneLocal.Length, pose.JointCount);
        Vector3[] positions = pose.LocalPositions;
        Quaternion[] rotations = pose.LocalRotations;
        Vector3[] scales = pose.LocalScales;

        for (int i = 0; i < count; i++)
        {
            _boneLocal[i] = new Transform(
                positions[i],
                RigTransformMath.NormalizeOrIdentity(rotations[i]),
                scales[i]);
        }

        RecomputeAllBoneGlobals();
    }

    /// <summary>
    /// Exports current local bone transforms from the rig hierarchy into <paramref name="pose"/> without allocating.
    /// </summary>
    /// <param name="pose">The destination skeleton pose.</param>
    public void ExportToPose(SkeletonPose pose)
    {
        ArgumentNullException.ThrowIfNull(pose);

        int count = System.Math.Min(_boneLocal.Length, pose.JointCount);
        Vector3[] positions = pose.LocalPositions;
        Quaternion[] rotations = pose.LocalRotations;
        Vector3[] scales = pose.LocalScales;

        for (int i = 0; i < count; i++)
        {
            Transform local = _boneLocal[i];
            positions[i] = local.Position;
            rotations[i] = local.Rotation;
            scales[i] = local.Scale;
        }
    }

    private Transform GetGlobalTransformInternal(RigElementKey key, int depth)
    {
        if (depth > 32 || !TryFindIndex(key, out int index))
        {
            return Transform.Identity;
        }

        switch (key.Kind)
        {
            case RigElementKind.Bone:
                return _boneGlobal[index];

            case RigElementKind.Control:
                {
                    RigElementKey parentKey = _controlParents[index];
                    return parentKey.IsValid
                        ? RigTransformMath.Compose(GetGlobalTransformInternal(parentKey, depth + 1), _controlLocal[index])
                        : _controlLocal[index];
                }

            case RigElementKind.Null:
                {
                    RigElementKey parentKey = _nullParents[index];
                    return parentKey.IsValid
                        ? RigTransformMath.Compose(GetGlobalTransformInternal(parentKey, depth + 1), _nullLocal[index])
                        : _nullLocal[index];
                }

            default:
                return Transform.Identity;
        }
    }

    private static Transform ClampControlTransform(RigControlDescriptor descriptor, Transform local)
    {
        Vector3 pos = descriptor.ControlType == RigControlType.Rotation
            ? descriptor.InitialTransform.Position
            : RigTransformMath.ClampVector3(local.Position, descriptor.MinTranslation, descriptor.MaxTranslation);

        Quaternion rot = descriptor.ControlType == RigControlType.Position
            ? RigTransformMath.NormalizeOrIdentity(descriptor.InitialTransform.Rotation)
            : RigTransformMath.NormalizeOrIdentity(local.Rotation);

        Vector3 scale = descriptor.ControlType == RigControlType.Transform
            ? local.Scale
            : descriptor.InitialTransform.Scale;

        return new Transform(pos, rot, scale);
    }

    private void BuildBoneEvalOrder()
    {
        int count = _boneParents.Length;
        bool[] placed = new bool[count];
        int written = 0;

        for (int pass = 0; pass < count && written < count; pass++)
        {
            bool progress = false;
            for (int i = 0; i < count; i++)
            {
                if (placed[i])
                {
                    continue;
                }

                int parent = _boneParents[i];
                if (parent < 0 || parent >= count || placed[parent])
                {
                    _boneEvalOrder[written++] = i;
                    placed[i] = true;
                    progress = true;
                }
            }

            if (!progress)
            {
                for (int i = 0; i < count; i++)
                {
                    if (!placed[i])
                    {
                        _boneEvalOrder[written++] = i;
                        placed[i] = true;
                    }
                }
            }
        }
    }

    private void RecomputeAllBoneGlobals()
    {
        int count = _boneEvalOrder.Length;
        for (int orderIdx = 0; orderIdx < count; orderIdx++)
        {
            int i = _boneEvalOrder[orderIdx];
            int parent = _boneParents[i];
            if ((uint)parent < (uint)count)
            {
                _boneGlobal[i] = RigTransformMath.Compose(_boneGlobal[parent], _boneLocal[i]);
            }
            else
            {
                _boneGlobal[i] = _boneLocal[i];
            }
        }
    }
}
