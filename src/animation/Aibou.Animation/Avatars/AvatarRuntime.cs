using System.Numerics;
using Aibou.Core.Deformation;
using Aibou.Animation.Blending;
using Aibou.Animation.Humanoid;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;

namespace Aibou.Animation.Avatars;

/// <summary>
/// Per-character evaluation state. Supply a freshly sampled or retargeted pose before the animation tick.
/// Inputs are keyed by name, never by the previous body's palette or morph indices.
/// </summary>
public sealed class AvatarRuntime
{
    private readonly IContentManager? _content;
    private readonly Dictionary<string, float> _inputs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Quaternion> _offsets = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string Role, Matrix4x4 Local)> _attachments = new(StringComparer.OrdinalIgnoreCase);
    private AvatarBody _body;
    private IAnimationSystem? _animation;
    private DeformationHandle _poseHandle;
    private DeformationHandle[] _streams = [];

    /// <summary>Pass content to resolve material baselines and full mesh morph counts.</summary>
    public AvatarRuntime(AibouModel model, AibouSkeleton skeleton, IContentManager? content = null)
        : this(model, SkeletonRoleProfile.Build(skeleton), content)
    {
    }

    /// <summary>Uses explicit role bindings for custom rigs and sockets.</summary>
    public AvatarRuntime(AibouModel model, SkeletonRoleProfile profile, IContentManager? content = null)
    {
        _content = content;
        _body = new AvatarBody(model, profile, content);
    }

    /// <summary>Current body's role bindings.</summary>
    public SkeletonRoleProfile Profile => _body.Profile;

    /// <summary>Final local pose, owned by the runtime and replaced on body changes.</summary>
    public SkeletonPose Pose => _body.Pose;

    /// <summary>Actor transform for world-space gaze, attachments and simulation.</summary>
    public Matrix4x4 RootWorldTransform { get; set; } = Matrix4x4.Identity;

    /// <summary>Optional world-space gaze point. Null leaves eye animation to the supplied pose and expressions.</summary>
    public Vector3? GazeTarget { get; set; }

    /// <summary>External world-space acceleration applied to all springs.</summary>
    public Vector3 Wind { get; set; }

    /// <summary>Optional in-place IK or control rig pass after expressions and gaze, before constraints and springs.</summary>
    public Action<SkeletonPose, float>? Procedural { get; set; }

    /// <summary>Sets a normalized named weight. Unknown names remain available for a subsequent body.</summary>
    public void SetExpression(string name, float weight)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!float.IsFinite(weight))
        {
            throw new ArgumentOutOfRangeException(nameof(weight));
        }

        _inputs[name] = Math.Clamp(weight, 0f, 1f);
    }

    /// <summary>Clears authored expression weights, not procedural gaze.</summary>
    public void ClearExpressions() => _inputs.Clear();

    /// <summary>Returns the weight after binary conversion and override attenuation in the last evaluation.</summary>
    public float GetExpression(string name) => _body.Expressions.Effective.GetValueOrDefault(name);

    /// <summary>Sets a persistent local rotation delta by semantic role, or joint name as a fallback.</summary>
    public void SetRotationOffset(string role, Quaternion rotation) =>
        _offsets[role] = SkeletonPose.NormalizeOrIdentity(rotation);

    /// <summary>Binds a named accessory socket to a role. It remains bound across avatar changes.</summary>
    public void SetAttachment(string name, string role, Matrix4x4 local)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        _attachments[name] = (role, local);
    }

    /// <summary>Removes a named socket without affecting the skeleton.</summary>
    public bool RemoveAttachment(string name) => _attachments.Remove(name);

    /// <summary>Resolves a socket, semantic role or joint name on the current body. Missing roles return false.</summary>
    public bool TryGetAttachment(string name, out Matrix4x4 world)
    {
        (string role, Matrix4x4 local) = _attachments.GetValueOrDefault(name, (name, Matrix4x4.Identity));
        if (_body.TryResolve(role, out int joint))
        {
            world = local * _body.Global(joint) * RootWorldTransform;
            return true;
        }

        world = default;
        return false;
    }

    /// <summary>Returns mesh-local weights, including zeros. Valid until the next evaluation or replacement.</summary>
    public ReadOnlySpan<float> GetMorphWeights(int primitiveIndex) => _body.Expressions.Morphs[primitiveIndex];

    /// <summary>Returns a blended absolute material parameter without modifying shared assets.</summary>
    public bool TryGetMaterialVector(int materialIndex, string parameter, out Vector4 value) =>
        _body.Expressions.Materials.TryGetValue((materialIndex, parameter), out value);

    /// <summary>Returns blended texture scale (XY) and offset (ZW) without modifying shared assets.</summary>
    public bool TryGetTextureTransform(int materialIndex, out Vector4 scaleOffset) =>
        TryGetMaterialVector(materialIndex, AvatarExpressions.TextureTransform, out scaleOffset);

    /// <summary>Creates a shared pose and independent expression streams. Call <see cref="Detach"/> before shutdown.</summary>
    public void Attach(IAnimationSystem animation)
    {
        ArgumentNullException.ThrowIfNull(animation);
        Detach();
        _streams = new DeformationHandle[_body.Expressions.Morphs.Length];
        _poseHandle = animation.CreateInstance(_body.Model.Skeleton);
        _animation = animation;
        try
        {
            for (int i = 0; i < _streams.Length; i++)
            {
                int count = _body.Expressions.Morphs[i].Length;
                _streams[i] = count == 0 ? _poseHandle : animation.CreateMorphStream(_poseHandle, count);
            }

            Publish();
        }
        catch
        {
            Detach();
            throw;
        }
    }

    /// <summary>Returns the handle for a primitive. Refresh these handles after replacement or reattachment.</summary>
    public DeformationHandle GetDeformation(int primitiveIndex) =>
        _animation is null ? DeformationHandle.None : _streams[primitiveIndex];

    /// <summary>Releases the animation pose and its dependent streams.</summary>
    public void Detach()
    {
        _animation?.DestroyInstance(_poseHandle);
        _animation = null;
        _poseHandle = default;
        _streams = [];
    }

    /// <summary>Rebuilds body-dependent bindings, preserving named inputs, root, gaze, wind and procedural callback.</summary>
    public void ReplaceAvatar(AibouModel model, AibouSkeleton skeleton) =>
        ReplaceAvatar(model, SkeletonRoleProfile.Build(skeleton));

    /// <summary>Rebinds the character to a replacement body with explicit role bindings.</summary>
    public void ReplaceAvatar(AibouModel model, SkeletonRoleProfile profile)
    {
        var next = new AvatarBody(model, profile, _content);
        IAnimationSystem? animation = _animation;
        Detach();
        _body = next;
        if (animation is not null)
        {
            Attach(animation);
        }
    }

    /// <summary>Discards simulation history without clearing named inputs, for teleports and discontinuities.</summary>
    public void Reset()
    {
        foreach (AvatarSpringChain chain in _body.Springs)
        {
            chain.Solver.Reset();
        }
    }

    /// <summary>Cold-starts at an externally sampled time. Replay fixed steps after this call for historical inertia.</summary>
    public void Seek(SkeletonPose pose)
    {
        Reset();
        Evaluate(pose, 0f);
    }

    /// <summary>Copies the input, applies named offsets, face/gaze, procedural work, constraints and springs, then publishes.</summary>
    public void Evaluate(SkeletonPose pose, float deltaSeconds)
    {
        if (pose.JointCount != Pose.JointCount || ReferenceEquals(pose, Pose))
        {
            throw new ArgumentException("Supply a separate sampled pose sized to this avatar.", nameof(pose));
        }

        if (!float.IsFinite(deltaSeconds) || deltaSeconds < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
        }

        Pose.CopyFrom(pose);
        foreach ((string role, Quaternion offset) in _offsets)
        {
            if (_body.TryResolve(role, out int joint))
            {
                Pose.LocalRotations[joint] = SkeletonPose.NormalizeOrIdentity(Pose.LocalRotations[joint] * offset);
            }
        }

        _body.ApplyFace(_inputs, GazeTarget, RootWorldTransform);
        Procedural?.Invoke(Pose, deltaSeconds);
        _body.ApplyConstraints();
        foreach (AvatarSpringChain chain in _body.Springs)
        {
            chain.Step(_body, RootWorldTransform, Wind, deltaSeconds);
        }

        Publish();
    }

    private void Publish()
    {
        if (_animation is null)
        {
            return;
        }

        for (int i = 0; i < Pose.JointCount; i++)
        {
            if (Profile.Skeleton.Joints[i].PrimaryJointIndex < 0)
            {
                _animation.SetJointLocalOverride(_poseHandle, i,
                    new Transform(Pose.LocalPositions[i], Pose.LocalRotations[i], Pose.LocalScales[i]));
            }
        }

        for (int i = 0; i < _streams.Length; i++)
        {
            ReadOnlySpan<float> weights = GetMorphWeights(i);
            for (int j = 0; j < weights.Length; j++)
            {
                _animation.SetMorphWeightOverride(_streams[i], j, weights[j]);
            }
        }
    }
}
