using System.Numerics;
using Aibou.Animation.Spring;
using Aibou.Content.Assets;

namespace Aibou.Animation.Avatars;

internal sealed class AvatarSpringChain
{
    private readonly AvatarSpring _chain;
    private readonly SpringBoneCollider[] _colliders;
    private Matrix4x4 _previousCenter = Matrix4x4.Identity;
    public SpringBoneSolver Solver { get; }

    public AvatarSpringChain(AvatarSpring chain)
    {
        _chain = chain;
        _colliders = new SpringBoneCollider[chain.ColliderIndices.Length];
        var configs = new SpringBoneJointConfig[Math.Max(0, chain.Joints.Length - 1)];
        for (int i = 0; i < configs.Length; i++)
        {
            AvatarSpringJoint joint = chain.Joints[i];
            configs[i] = new SpringBoneJointConfig
            {
                JointIndex = joint.JointIndex,
                Stiffness = joint.Stiffness,
                GravityDirection = joint.GravityDirection,
                GravityPower = joint.GravityPower,
                Drag = joint.DragForce,
            };
        }

        Solver = new SpringBoneSolver(configs);
    }

    public void Step(AvatarBody body, Matrix4x4 root, Vector3 wind, float deltaSeconds)
    {
        if (deltaSeconds <= 0f)
        {
            return;
        }

        if (_chain.CenterJointIndex >= 0)
        {
            Matrix4x4 center = body.Global(_chain.CenterJointIndex) * root;
            if (Matrix4x4.Invert(_previousCenter, out Matrix4x4 inverse))
            {
                Solver.MoveCenter(inverse * center);
            }
            else
            {
                Solver.Reset();
            }

            _previousCenter = center;
        }

        for (int i = 0; i < _colliders.Length; i++)
        {
            AvatarCollider collider = body.Model.Avatar.Colliders[_chain.ColliderIndices[i]];
            Matrix4x4 matrix = body.Global(collider.JointIndex) * root;
            Vector3 start = Vector3.Transform(collider.Offset, matrix);
            float radius = collider.Radius * MaxScale(matrix);
            _colliders[i] = collider.Offset == collider.Tail
                ? SpringBoneCollider.CreateSphere(start, radius)
                : SpringBoneCollider.CreateCapsule(start, Vector3.Transform(collider.Tail, matrix), radius);
        }

        for (int i = 0; i < Solver.JointCount; i++)
        {
            AvatarSpringJoint joint = _chain.Joints[i];
            Matrix4x4 head = body.Global(joint.JointIndex) * root;
            Matrix4x4 tail = body.Global(_chain.Joints[i + 1].JointIndex) * root;
            if (!Matrix4x4.Invert(head, out Matrix4x4 inverseHead))
            {
                Solver.Reset();
                return;
            }

            Vector3 axis = Vector3.Transform(tail.Translation, inverseHead);
            Solver.SetAnimatedSegment(i, axis, body.Pose.LocalRotations[joint.JointIndex],
                Vector3.Distance(head.Translation, tail.Translation), joint.HitRadius * MaxScale(head));
        }

        Solver.Step(deltaSeconds, _colliders, wind, body.Pose, body.Profile.Skeleton, root);
    }

    private static float MaxScale(Matrix4x4 matrix)
    {
        float x = new Vector3(matrix.M11, matrix.M12, matrix.M13).LengthSquared();
        float y = new Vector3(matrix.M21, matrix.M22, matrix.M23).LengthSquared();
        float z = new Vector3(matrix.M31, matrix.M32, matrix.M33).LengthSquared();
        return MathF.Sqrt(MathF.Max(x, MathF.Max(y, z)));
    }
}
