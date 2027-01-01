using System.Numerics;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Deformation;
using Aibou.Core.Math;
using static Aibou.Content.Assets.MaterialParameterNames;

namespace Aibou.Rendering.Anime;

/// <summary>Live Standard-renderer instance. Owns its asset registrations and animation pose for its lifetime.</summary>
public sealed class AnimeActor : IDisposable
{
    private readonly RenderScene scene;
    private readonly IAnimationSystem animation;
    private readonly AssetHandle<AibouSkeleton> skeleton;
    private readonly AssetHandle<AibouMesh> geometry;
    private readonly AssetHandle<AibouTexture> texture;
    private readonly AssetHandle<AibouMaterial> material;
    private readonly ContentManager content;
    private readonly int head;
    private readonly Transform rest;
    private readonly AnimeCharacter model;
    private AnimeMotion? motion;
    private readonly Vector3 clothShade;
    private bool disposed;

    /// <summary>Registers one character. Register AnimeSurface with the renderer's material system before drawing.</summary>
    public AnimeActor(AnimeCharacter character, ContentManager assets, IAnimationSystem animation, RenderScene scene)
    {
        this.scene = scene;
        this.animation = animation;
        content = assets;
        model = character;
        head = character.Skeleton.HeadBoneIndex;
        rest = character.Skeleton.Joints[head].RestLocalTransform;
        clothShade = character.ClothShade;
        skeleton = assets.RegisterSkeleton(character.Skeleton);
        assets.Retain(skeleton);
        geometry = assets.RegisterMesh(character.Mesh);
        assets.Retain(geometry);
        texture = assets.RegisterTexture(character.Atlas);
        assets.Retain(texture);
        material = assets.RegisterMaterial(new AibouMaterial
        {
            Name = character.Mesh.Name,
            ShaderSurfaceContractId = AnimeSurface.Surface.ContractAssetId,
            ShaderSurfaceId = AnimeSurface.Surface.SurfaceId,
            ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
            CullMode = MaterialCullMode.None,
            Scalars = { [OutlineWidth] = .00128f, [OutlineMinPixelWidth] = .66f },
            Vectors =
            {
                [OutlineColor] = new(.006f, .006f, .014f, 1),
                [Custom1] = character.Landmarks,
                [Custom2] = new(character.SkinShade, 1),
                [Custom3] = new(character.ClothShade, 0)
            },
            Textures = { [Custom0] = texture }
        });
        assets.Retain(material);
        Deformation = animation.CreateInstance(skeleton, character.Mesh.MorphTargets.Length,
            character.Mesh.Bounds.Max.Length() + .25f);
        Instance = scene.AddInstance(geometry, material, Matrix4x4.Identity, Deformation);
    }

    /// <summary>Scene handle for placing the actor and applying overrides.</summary>
    public uint Instance { get; }
    /// <summary>Animation handle for the skeleton and its morph stream.</summary>
    public DeformationHandle Deformation { get; }

    /// <summary>Animate a full body and its secondary joints, then update the view-dependent expression.</summary>
    public void Animate(Vector3 direction, Quaternion rotation, AnimePose pose, float phase, float seconds,
        Vector3 wind = default, float blink = 0, float smile = 0)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        motion ??= new(model);
        scene.TryGetInstance(Instance, out RenderInstance instance);
        motion.Sample(pose, phase, rotation, seconds, instance.WorldMatrix, wind);
        var local = motion.Pose;
        for (int i = 0; i < local.JointCount; i++)
        {
            animation.SetJointLocalOverride(Deformation, i, new(local.LocalPositions[i], local.LocalRotations[i], local.LocalScales[i]));
        }
        Quaternion orientation = local.LocalRotations[head];
        for (int i = model.Skeleton.Joints[head].ParentIndex; i >= 0; i = model.Skeleton.Joints[i].ParentIndex)
        {
            orientation = local.LocalRotations[i] * orientation;
        }
        Expression(direction, orientation, blink, smile);
    }

    /// <summary>Updates the local joint, profile weights and expression row. Direction points to the camera in character space.</summary>
    public void Update(Vector3 direction, Quaternion rotation, float blink = 0, float smile = 0)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (motion is not null)
        {
            motion.Reset();
            for (int i = 0; i < model.Skeleton.Joints.Length; i++)
            {
                animation.SetJointLocalOverride(Deformation, i, model.Skeleton.Joints[i].RestLocalTransform);
            }
            motion = null;
        }
        animation.SetJointLocalOverride(Deformation, head, rest with { Rotation = rotation });
        Expression(direction, rotation, blink, smile);
    }

    private void Expression(Vector3 direction, Quaternion rotation, float blink, float smile)
    {
        Vector4 pose = AnimeCharacter.Pose(Vector3.Transform(direction, Quaternion.Inverse(rotation)), blink, smile);
        Vector4 weights = AnimeCharacter.Weights(pose.X);
        for (int i = 0; i < 4; i++)
        {
            animation.SetMorphWeightOverride(Deformation, i, weights[i]);
        }
        animation.SetMorphWeightOverride(Deformation, 4, AnimeCharacter.ProfileWeight(pose.X));
        if (model.Mesh.MorphTargets.Length > 5)
        {
            animation.SetMorphWeightOverride(Deformation, 5, AnimeCharacter.QuarterWeight(pose.X));
        }
        scene.SetMaterialCustomVector(Instance, Custom0, pose);
        if (scene.TryGetInstance(Instance, out RenderInstance instance))
        {
            Vector3 forward = Vector3.TransformNormal(Vector3.Transform(Vector3.UnitZ, rotation), instance.WorldMatrix);
            scene.SetMaterialCustomVector(Instance, Custom3, new(clothShade, MathF.Atan2(forward.X, forward.Z)));
        }
    }

    /// <summary>Removes the scene instance and pose, then releases the actor's asset references.</summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        scene.RemoveInstance(Instance);
        animation.DestroyInstance(Deformation);
        content.Release(geometry);
        content.Release(material);
        content.Release(texture);
        content.Release(skeleton);
    }
}
