using System.Numerics;
using Aibou.Animation.Blending;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core.Math;

namespace Aibou.Animation.Humanoid;

/// <summary>Samples a VRMA source clip and transfers its humanoid pose onto a bound target rig.</summary>
public sealed class VrmaPlayer
{
    private readonly AibouSkeleton _source;
    private readonly AibouAnimationClip _clip;
    private readonly VrmaRetargeter _retargeter;
    private readonly Transform[] _locals;
    private readonly Dictionary<string, float> _expressions = new(StringComparer.Ordinal);
    private readonly List<(int Joint, string Name)> _expressionTracks = [];
    private readonly int _lookAt = -1;

    /// <summary>Creates a player from a matching source skeleton and clip, with a target map containing its bind pose.</summary>
    public VrmaPlayer(AibouSkeleton source, AibouAnimationClip clip, HumanoidAvatarMap targetMap)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentNullException.ThrowIfNull(targetMap);
        _source = source;
        _clip = clip;
        _locals = new Transform[source.Joints.Length];
        SourcePose = new SkeletonPose(source);
        _retargeter = new VrmaRetargeter(HumanoidAvatarMap.BuildFromSkeleton(source), targetMap);
        foreach (JointAnimationChannel channel in clip.JointChannels)
        {
            if ((uint)channel.JointIndex >= (uint)source.Joints.Length)
            {
                throw new ArgumentException("Clip references a joint outside the VRMA source skeleton.", nameof(clip));
            }
            SkeletonJoint joint = source.Joints[channel.JointIndex];
            if (joint.Name.StartsWith(VrmaAssetImporter.ExpressionPrefix, StringComparison.Ordinal))
            {
                string name = joint.Name[VrmaAssetImporter.ExpressionPrefix.Length..];
                _expressionTracks.Add((channel.JointIndex, name));
                _expressions.Add(name, 0);
            }
            else if (joint.Name == VrmaAssetImporter.LookAtJoint)
            {
                _lookAt = channel.JointIndex;
                LookAtOffsetFromHeadBone = joint.RestLocalTransform.Position;
            }
        }
    }

    /// <summary>Gets the current source pose, including any joints outside the humanoid retargeter's bone set.</summary>
    public SkeletonPose SourcePose { get; }

    /// <summary>Gets the current clamped preset and custom expression weights by VRM name.</summary>
    public IReadOnlyDictionary<string, float> Expressions => _expressions;

    /// <summary>Gets the current local gaze rotation (+Z forward), or null when no gaze track is present.</summary>
    public Quaternion? LookAtRotation => _lookAt >= 0 ? SourcePose.LocalRotations[_lookAt] : null;

    /// <summary>Gets the source gaze origin relative to the head.</summary>
    public Vector3 LookAtOffsetFromHeadBone { get; }

    /// <summary>Samples absolute time, clamped or looped, and writes mapped joints into the caller's target pose.</summary>
    public void Sample(float timeSeconds, SkeletonPose targetPose, bool loop = false)
    {
        ArgumentNullException.ThrowIfNull(targetPose);
        if (!float.IsFinite(timeSeconds))
        {
            throw new ArgumentOutOfRangeException(nameof(timeSeconds));
        }
        if (loop && _clip.DurationSeconds > 0)
        {
            timeSeconds %= _clip.DurationSeconds;
            if (timeSeconds < 0)
            {
                timeSeconds += _clip.DurationSeconds;
            }
        }

        for (int i = 0; i < _locals.Length; i++)
        {
            _locals[i] = _source.Joints[i].RestLocalTransform;
        }
        AnimationSubsystem.SampleClip(_clip, timeSeconds, _locals, Span<float>.Empty, _locals.Length, 0);
        for (int i = 0; i < _locals.Length; i++)
        {
            SourcePose.LocalPositions[i] = _locals[i].Position;
            SourcePose.LocalRotations[i] = SkeletonPose.NormalizeOrIdentity(_locals[i].Rotation);
            SourcePose.LocalScales[i] = _locals[i].Scale;
        }
        foreach (var (joint, name) in _expressionTracks)
        {
            _expressions[name] = Math.Clamp(_locals[joint].Position.X, 0f, 1f);
        }
        _retargeter.Retarget(SourcePose, targetPose);
    }
}
