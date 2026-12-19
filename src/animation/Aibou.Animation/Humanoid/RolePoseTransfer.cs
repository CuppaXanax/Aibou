using System.Numerics;
using Aibou.Animation.Blending;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Animation.Humanoid;

internal sealed class RolePoseTransfer
{
    private readonly SkeletonRoleProfile _source;
    private readonly SkeletonRoleProfile _target;
    private readonly Quaternion[] _sourceGlobals;
    private readonly Quaternion[] _targetGlobals;
    private readonly int[] _sourceIndices;
    private readonly Quaternion[] _bindOffsets;
    private readonly bool[] _translate;
    private readonly int _collapseHips = -1;

    internal RolePoseTransfer(SkeletonRoleProfile source, SkeletonRoleProfile target)
    {
        _source = source;
        _target = target;
        _sourceGlobals = new Quaternion[source.Skeleton.Joints.Length];
        int count = target.Skeleton.Joints.Length;
        _targetGlobals = new Quaternion[count];
        _sourceIndices = new int[count];
        Array.Fill(_sourceIndices, -1);
        _bindOffsets = new Quaternion[count];
        _translate = new bool[count];
        bool sharedRoot = source.Roles.ContainsKey("Root") && target.Roles.ContainsKey("Root");
        foreach ((string role, int dst) in target.Roles)
        {
            if (!source.Roles.TryGetValue(role, out int src))
            {
                continue;
            }

            _sourceIndices[dst] = src;
            _bindOffsets[dst] = Quaternion.Conjugate(source.Bind.Globals[src].Rotation) * target.Bind.Globals[dst].Rotation;
            bool hips = role.Equals("Hips", StringComparison.OrdinalIgnoreCase);
            _translate[dst] = hips || role.Equals("Root", StringComparison.OrdinalIgnoreCase) ||
                (source.Kind == SkeletonProfileKind.Custom && target.Kind == SkeletonProfileKind.Custom);
            if (hips && !sharedRoot)
            {
                _collapseHips = dst;
            }
        }
    }

    internal void Apply(SkeletonPose source, SkeletonPose target, float ratio)
    {
        if (source.JointCount != _sourceGlobals.Length || target.JointCount != _targetGlobals.Length)
        {
            throw new ArgumentException("Pose sizes must match their skeleton profiles.");
        }

        foreach (int src in _source.Bind.Order)
        {
            int parent = _source.Skeleton.Joints[src].ParentIndex;
            Quaternion parentRotation = parent < 0 ? Quaternion.Identity : _sourceGlobals[parent];
            _sourceGlobals[src] = SkeletonPose.NormalizeOrIdentity(parentRotation * SkeletonPose.NormalizeOrIdentity(source.LocalRotations[src]));
        }

        foreach (int dst in _target.Bind.Order)
        {
            int parent = _target.Skeleton.Joints[dst].ParentIndex;
            Quaternion parentRotation = parent < 0 ? Quaternion.Identity : _targetGlobals[parent];
            int src = _sourceIndices[dst];
            if (src < 0)
            {
                _targetGlobals[dst] = SkeletonPose.NormalizeOrIdentity(parentRotation * SkeletonPose.NormalizeOrIdentity(target.LocalRotations[dst]));
                continue;
            }

            // Reconstruct local rotation under the *animated* target parent. This folds
            // skipped spine, neck and helper rotations into the next shared descendant once.
            _targetGlobals[dst] = SkeletonPose.NormalizeOrIdentity(_sourceGlobals[src] * _bindOffsets[dst]);
            target.LocalRotations[dst] = SkeletonPose.NormalizeOrIdentity(Quaternion.Conjugate(parentRotation) * _targetGlobals[dst]);
            if (_translate[dst])
            {
                SkeletonJoint sourceJoint = _source.Skeleton.Joints[src];
                SkeletonJoint targetJoint = _target.Skeleton.Joints[dst];
                Transform sourceFrame = _source.Bind.Parent(sourceJoint.ParentIndex);
                Transform targetFrame = _target.Bind.Parent(parent);
                Vector3 localDelta = source.LocalPositions[src] - sourceJoint.RestLocalTransform.Position;
                Vector3 delta = dst == _collapseHips
                    ? ModelDisplacement(source, src)
                    : Vector3.Transform(localDelta * sourceFrame.Scale, sourceFrame.Rotation);
                Vector3 offset = Vector3.Transform(delta * ratio, Quaternion.Conjugate(targetFrame.Rotation));
                Vector3 scale = targetFrame.Scale;
                target.LocalPositions[dst] = targetJoint.RestLocalTransform.Position +
                    new Vector3(Divide(offset.X, scale.X), Divide(offset.Y, scale.Y), Divide(offset.Z, scale.Z));
            }
        }
    }

    private Vector3 ModelDisplacement(SkeletonPose source, int joint)
    {
        Vector3 position = Vector3.Zero;
        for (int i = joint; i >= 0; i = _source.Skeleton.Joints[i].ParentIndex)
        {
            int parent = _source.Skeleton.Joints[i].ParentIndex;
            position += parent < 0 ? source.LocalPositions[i] :
                Vector3.Transform(source.LocalPositions[i] * _source.Bind.Globals[parent].Scale, _sourceGlobals[parent]);
        }

        return position - _source.Bind.Globals[joint].Position;
    }

    private static float Divide(float offset, float scale) =>
        MathF.Abs(scale) > 1e-7f && float.IsFinite(offset) ? offset / scale : 0f;
}
