using System.Numerics;
using Aibou.Animation.Blending;
using Aibou.Animation.Humanoid;
using Aibou.Animation.IK;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Animation.Avatars;

internal sealed class AvatarBody
{
    private readonly Dictionary<string, int> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly AvatarConstraint[] _constraints;
    private readonly Quaternion[] _rest;
    private readonly int _head;
    private readonly LookAtConstraint _fallbackGaze = new();

    public AibouModel Model { get; }
    public SkeletonRoleProfile Profile { get; }
    public SkeletonPose Pose { get; }
    public AvatarExpressions Expressions { get; }
    public AvatarSpringChain[] Springs { get; }

    public AvatarBody(AibouModel model, SkeletonRoleProfile profile, IContentManager? content)
    {
        Model = model;
        Profile = profile;
        AibouSkeleton skeleton = profile.Skeleton;
        Pose = new SkeletonPose(skeleton);
        _rest = new Quaternion[Pose.JointCount];
        for (int i = 0; i < Pose.JointCount; i++)
        {
            SkeletonJoint joint = skeleton.Joints[i];
            if (joint.PrimaryJointIndex < 0 && joint.Name.Length > 0)
            {
                _names.TryAdd(joint.Name, i);
            }

            Quaternion parent = joint.ParentIndex < 0 ? Quaternion.Identity : _rest[joint.ParentIndex];
            _rest[i] = SkeletonPose.NormalizeOrIdentity(parent * Pose.LocalRotations[i]);
        }

        _head = TryResolve("Head", out int head) ? head : skeleton.HeadBoneIndex;
        Expressions = new AvatarExpressions(model, content);
        _constraints = OrderConstraints(model.Avatar.Constraints, skeleton.Joints);
        Springs = Array.ConvertAll(model.Avatar.Springs, static spring => new AvatarSpringChain(spring));
    }

    public bool TryResolve(string role, out int joint) =>
        Profile.Roles.TryGetValue(role, out joint) || _names.TryGetValue(role, out joint);

    public Matrix4x4 Global(int joint)
    {
        Matrix4x4 result = Matrix4x4.Identity;
        for (int i = joint; i >= 0; i = Profile.Skeleton.Joints[i].ParentIndex)
        {
            result *= new Transform(Pose.LocalPositions[i], Pose.LocalRotations[i], Pose.LocalScales[i]).ToMatrix();
        }

        return result;
    }

    public void ApplyFace(Dictionary<string, float> inputs, Vector3? gazeTarget, Matrix4x4 root)
    {
        if (gazeTarget is not { } target || _head < 0)
        {
            Expressions.Apply(inputs, default, Pose);
            return;
        }

        // A non-VRM replacement body may provide only a head role, not eye range maps.
        if (Model.Avatar.LookAt is not { } look)
        {
            _fallbackGaze.Weight = Expressions.Apply(inputs, default, Pose);
            _fallbackGaze.LocalForwardAxis = Vector3.Transform(-Vector3.UnitZ, Quaternion.Conjugate(_rest[_head]));
            _fallbackGaze.Apply(Pose, Profile.Skeleton, _head, target, 0f, root);
            return;
        }

        if (!Matrix4x4.Invert(Global(_head) * root, out Matrix4x4 inverseHead))
        {
            Expressions.Apply(inputs, default, Pose);
            return;
        }

        Vector3 local = Vector3.Transform(target, inverseHead) - look.OffsetFromHead;
        if (!local.TryNormalize(out Vector3 direction))
        {
            Expressions.Apply(inputs, default, Pose);
            return;
        }

        // Measure in the model's neutral frame, not the DCC-specific local axes of the head.
        direction = Vector3.Transform(direction, _rest[_head]);
        float yaw = MathF.Atan2(direction.X, -direction.Z) * (180f / MathF.PI);
        float pitch = MathF.Asin(Math.Clamp(direction.Y, -1f, 1f)) * (180f / MathF.PI);
        float outer = Map(look.HorizontalOuter, yaw);
        float vertical = Map(pitch > 0f ? look.VerticalUp : look.VerticalDown, pitch);
        if (look.UseExpressions)
        {
            Expressions.Apply(inputs, new Vector2(outer, vertical), Pose);
            return;
        }

        float factor = Expressions.Apply(inputs, default, Pose);
        float inner = Map(look.HorizontalInner, yaw);
        RotateEye("LeftEye", yaw > 0f ? inner : outer, vertical, factor);
        RotateEye("RightEye", yaw < 0f ? inner : outer, vertical, factor);
    }

    private static float Map(AvatarRangeMap range, float degrees) => range.InputMaxDegrees > 0f
        ? Math.Clamp(degrees / range.InputMaxDegrees, -1f, 1f) * range.OutputScale : 0f;

    private void RotateEye(string role, float horizontal, float vertical, float factor)
    {
        if (factor > 0f && TryResolve(role, out int eye))
        {
            float radians = factor * (MathF.PI / 180f);
            Quaternion delta = Quaternion.CreateFromYawPitchRoll(-horizontal * radians, vertical * radians, 0f);
            Quaternion localDelta = Quaternion.Conjugate(_rest[eye]) * delta * _rest[eye];
            Pose.LocalRotations[eye] = SkeletonPose.NormalizeOrIdentity(Pose.LocalRotations[eye] * localDelta);
        }
    }

    public void ApplyConstraints()
    {
        SkeletonJoint[] joints = Profile.Skeleton.Joints;
        foreach (AvatarConstraint constraint in _constraints)
        {
            int dst = constraint.JointIndex;
            int src = constraint.SourceJointIndex;
            Quaternion rest = joints[dst].RestLocalTransform.Rotation;
            Quaternion sourceRest = joints[src].RestLocalTransform.Rotation;
            Quaternion target;
            if (constraint.Kind == AvatarConstraintKind.Aim)
            {
                Matrix4x4 parent = Global(joints[dst].ParentIndex);
                if (!Matrix4x4.Invert(parent, out Matrix4x4 inverseParent))
                {
                    continue;
                }

                Vector3 source = Vector3.Transform(Global(src).Translation, inverseParent);
                Vector3 axis = Vector3.Transform(constraint.Axis, rest);
                Vector3 direction = (source - Pose.LocalPositions[dst]).NormalizeSafe(axis);
                target = QuaternionMathExtensions.FromToRotation(axis, direction) * rest;
            }
            else if (constraint.Kind == AvatarConstraintKind.Roll)
            {
                Quaternion parentDelta = Pose.LocalRotations[src] * Quaternion.Conjugate(sourceRest);
                Quaternion delta = Quaternion.Conjugate(rest) * parentDelta * rest;
                Vector3 axis = constraint.Axis;
                Quaternion swing = QuaternionMathExtensions.FromToRotation(axis, Vector3.Transform(axis, delta));
                target = rest * Quaternion.Conjugate(swing) * delta;
            }
            else
            {
                target = rest * Quaternion.Conjugate(sourceRest) * Pose.LocalRotations[src];
            }

            Pose.LocalRotations[dst] = SkeletonPose.NormalizeOrIdentity(
                Quaternion.Slerp(rest, target, Math.Clamp(constraint.Weight, 0f, 1f)));
        }
    }

    private static AvatarConstraint[] OrderConstraints(AvatarConstraint[] constraints, SkeletonJoint[] joints)
    {
        if (constraints.Length == 0)
        {
            return [];
        }

        var byJoint = constraints.ToDictionary(c => c.JointIndex);
        var visiting = new HashSet<int>();
        var result = new List<AvatarConstraint>(constraints.Length);
        foreach (AvatarConstraint constraint in constraints)
        {
            Visit(constraint.JointIndex);
        }

        return result.ToArray();

        void Visit(int joint)
        {
            if (!byJoint.TryGetValue(joint, out AvatarConstraint constraint))
            {
                return;
            }

            if (!visiting.Add(joint))
            {
                throw new ArgumentException("Cyclic avatar constraint dependency.", nameof(constraints));
            }

            // Aim reads positions (both parent chains); rotation and roll only read the source local rotation.
            if (constraint.Kind == AvatarConstraintKind.Aim)
            {
                VisitParents(joint);
                VisitParents(constraint.SourceJointIndex);
            }
            else
            {
                Visit(constraint.SourceJointIndex);
            }

            result.Add(constraint);
            visiting.Remove(joint);
            byJoint.Remove(joint);
        }

        void VisitParents(int joint)
        {
            for (int i = joints[joint].ParentIndex; i >= 0; i = joints[i].ParentIndex)
            {
                Visit(i);
            }
        }
    }
}
