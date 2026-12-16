using System.Numerics;

namespace Aibou.Animation.Vector;

/// <summary>Validates and evaluates a hierarchical 2D cutout rig.</summary>
public sealed class VectorRig
{
    private readonly VectorRigBone[] _bones;
    private readonly Dictionary<string, int> _indices;
    private readonly int[] _evaluationOrder;
    private readonly object _poseOwner = new();

    /// <summary>Creates a rig and validates unique names, parents, and acyclic hierarchy.</summary>
    public VectorRig(IEnumerable<VectorRigBone> bones)
    {
        ArgumentNullException.ThrowIfNull(bones);
        _bones = bones.ToArray();
        _indices = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < _bones.Length; i++)
        {
            VectorRigBone bone = _bones[i];
            ArgumentException.ThrowIfNullOrWhiteSpace(bone.Name);
            if (!float.IsFinite(bone.Rotation) || !float.IsFinite(bone.Length) || bone.Length < 0 ||
                !float.IsFinite(bone.Position.X) || !float.IsFinite(bone.Position.Y))
            {
                throw new ArgumentException($"Bone '{bone.Name}' contains invalid values.", nameof(bones));
            }

            if (!_indices.TryAdd(bone.Name, i))
            {
                throw new ArgumentException($"Duplicate bone '{bone.Name}'.", nameof(bones));
            }
        }

        for (int i = 0; i < _bones.Length; i++)
        {
            if (_bones[i].Parent is string parent && !_indices.ContainsKey(parent))
            {
                throw new ArgumentException($"Bone '{_bones[i].Name}' has missing parent '{parent}'.", nameof(bones));
            }
        }

        _evaluationOrder = BuildEvaluationOrder();
    }

    /// <summary>Gets the authored bones.</summary>
    public ReadOnlyMemory<VectorRigBone> Bones => _bones;

    /// <summary>Evaluates global bone transforms.</summary>
    public VectorRigPose Evaluate()
    {
        VectorRigPose pose = CreatePose();
        Evaluate(pose);
        return pose;
    }

    /// <summary>Creates reusable pose storage for allocation-free rig evaluation.</summary>
    public VectorRigPose CreatePose() => new(_poseOwner, _bones.Length);

    /// <summary>Evaluates into compatible reusable storage without allocating.</summary>
    public void Evaluate(VectorRigPose pose)
    {
        ArgumentNullException.ThrowIfNull(pose);
        if (!pose.BelongsTo(_poseOwner))
        {
            throw new ArgumentException("Pose storage was created by a different rig.", nameof(pose));
        }

        pose.Clear();
        for (int i = 0; i < _evaluationOrder.Length; i++)
        {
            VectorRigBone bone = _bones[_evaluationOrder[i]];
            VectorTransform2D transform = new(bone.Position, bone.Rotation, Vector2.One);
            if (bone.Parent is string parent)
            {
                _ = pose.TryGetTransform(parent, out VectorTransform2D parentTransform);
                transform = new(Vector2.Transform(transform.Position, parentTransform.ToMatrix()),
                    parentTransform.Rotation + transform.Rotation, Vector2.One, parentTransform.Opacity);
            }

            pose.Set(bone.Name, transform);
        }
    }

    /// <summary>Solves planar two-bone inverse kinematics and returns the two local joint angles.</summary>
    public static (float RootAngle, float JointAngle) SolveTwoBone(Vector2 target, float upperLength, float lowerLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(upperLength);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(lowerLength);
        if (!float.IsFinite(target.X) || !float.IsFinite(target.Y))
        {
            throw new ArgumentOutOfRangeException(nameof(target));
        }

        float distance = Math.Clamp(target.Length(), MathF.Abs(upperLength - lowerLength) + 1e-5f, upperLength + lowerLength - 1e-5f);
        float root = MathF.Atan2(target.Y, target.X) -
            MathF.Acos(Math.Clamp((upperLength * upperLength + distance * distance - lowerLength * lowerLength) /
                (2 * upperLength * distance), -1, 1));
        float joint = MathF.PI - MathF.Acos(Math.Clamp((upperLength * upperLength + lowerLength * lowerLength - distance * distance) /
            (2 * upperLength * lowerLength), -1, 1));
        return (root, joint);
    }

    private int[] BuildEvaluationOrder()
    {
        byte[] marks = new byte[_bones.Length];
        List<int> order = new(_bones.Length);
        for (int i = 0; i < _bones.Length; i++)
        {
            Visit(i);
        }

        return order.ToArray();

        void Visit(int index)
        {
            if (marks[index] == 1)
            {
                throw new ArgumentException($"Rig cycle includes bone '{_bones[index].Name}'.");
            }

            if (marks[index] == 2)
            {
                return;
            }

            marks[index] = 1;
            if (_bones[index].Parent is string parent)
            {
                Visit(_indices[parent]);
            }

            marks[index] = 2;
            order.Add(index);
        }
    }
}
