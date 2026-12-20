using System.Numerics;
using Aibou.Core.Deformation;
using Aibou.Content;
using Aibou.Rendering;
using Aibou.World.Components;

namespace Aibou.World.Systems;

/// <summary>
/// Synchronizes unmanaged <see cref="CameraData"/>, <see cref="DirectionalLightData"/>, and <see cref="RenderModelData"/> tables to <see cref="RenderScene"/> in batch during <see cref="TickPhase.RenderSync"/>.
/// </summary>
public sealed class RenderSyncSystem : IWorldSystem
{
    private readonly struct ModelBinding
    {
        public readonly uint Generation;
        public readonly uint[] InstanceIds;

        public ModelBinding(uint generation, uint[] instanceIds)
        {
            Generation = generation;
            InstanceIds = instanceIds;
        }
    }

    private readonly Dictionary<int, ModelBinding> _modelBindings = new();
    private readonly RenderScene? _sceneOverride;
    private RendererSubsystem? _renderer;
    private EntityWorld? _attachedWorld;

    /// <summary>
    /// Initializes a new instance of the <see cref="RenderSyncSystem"/> class.
    /// </summary>
    public RenderSyncSystem(RenderScene? sceneOverride = null)
    {
        _sceneOverride = sceneOverride;
    }

    /// <inheritdoc />
    public TickPhase Phase => TickPhase.RenderSync;

    /// <inheritdoc />
    public SystemAccessDescriptor Access { get; } = new SystemAccessDescriptor()
        .Read<Transform3DAccess>()
        .Read<RenderPoseOffset>()
        .Read<CameraData>()
        .Read<DirectionalLightData>()
        .Write<RenderModelData>()
        .Read<AnimatorData>();

    /// <inheritdoc />
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Implements IWorldSystem.ConfigureAccess.")]
    public void ConfigureAccess(SystemAccessDescriptor access)
    {
        access.Read<Transform3DAccess>()
              .Read<RenderPoseOffset>()
              .Read<CameraData>()
              .Read<DirectionalLightData>()
              .Write<RenderModelData>()
              .Read<AnimatorData>();
    }

    internal void Attach(EntityWorld world)
    {
        _attachedWorld = world;
        _renderer = world.Services?.GetService<RendererSubsystem>();
        world.Table<RenderModelData>().Removed = OnRenderModelRemoved;
    }

    private void OnRenderModelRemoved(EntityId entity, ref RenderModelData data)
    {
        if (!_modelBindings.Remove(entity.SlotIndex, out ModelBinding binding))
        {
            return;
        }

        if (binding.Generation != entity.Generation)
        {
            return;
        }

        var scene = _sceneOverride ?? _renderer?.Scene ?? _attachedWorld?.Services?.GetService<RendererSubsystem>()?.Scene;
        if (scene is not null)
        {
            uint[] instanceIds = binding.InstanceIds;
            for (int i = 0; i < instanceIds.Length; i++)
            {
                scene.RemoveInstance(instanceIds[i]);
            }
        }
    }

    /// <inheritdoc />
    public void Execute(EntityWorld world, float deltaTime)
    {
        if (!ReferenceEquals(_attachedWorld, world))
        {
            Attach(world);
        }

        var renderer = world.Services?.GetService<RendererSubsystem>();
        var scene = _sceneOverride ?? renderer?.Scene;
        if (scene is null)
        {
            return;
        }

        _renderer = renderer;

        var transforms = world.Transforms;
        var offsetTable = world.Table<RenderPoseOffset>();

        // 1. Sync primary camera
        var camTable = world.Table<CameraData>();
        var camValues = camTable.ReadOnlyValues;
        var camEntities = camTable.Entities;
        for (int i = 0; i < camValues.Length; i++)
        {
            if (camValues[i].IsPrimary == 0)
            {
                continue;
            }

            ref var cam = ref scene.Camera;
            Matrix4x4 worldMatrix = GetRenderWorldMatrix(transforms, offsetTable, camEntities[i]);
            cam.Position = worldMatrix.Translation;

            if (camValues[i].Orientation == CameraOrientationMode.EntityRotation)
            {
                Vector3 forward = Vector3.Normalize(new Vector3(-worldMatrix.M31, -worldMatrix.M32, -worldMatrix.M33));
                Vector3 up = Vector3.Normalize(new Vector3(worldMatrix.M21, worldMatrix.M22, worldMatrix.M23));
                cam.Target = cam.Position + forward;
                cam.Up = up;
            }
            else
            {
                cam.Target = camValues[i].LookAtTarget;
                cam.Up = Vector3.UnitY;
            }

            cam.FovYRadians = camValues[i].FovYRadians;
            cam.NearPlane = camValues[i].NearPlane > 0f ? camValues[i].NearPlane : 0.1f;
            cam.FarPlane = camValues[i].FarPlane > 0f ? camValues[i].FarPlane : 100.0f;
            break;
        }

        // 2. Sync primary directional light
        var lightTable = world.Table<DirectionalLightData>();
        var lightValues = lightTable.ReadOnlyValues;
        if (lightValues.Length > 0)
        {
            ref var sun = ref scene.SunLight;
            sun.Direction = lightValues[0].Direction;
            sun.Color = lightValues[0].Color;
            sun.Intensity = lightValues[0].Intensity;
        }

        // 3. Sync renderable models (lazily registering primitives on first frame, zero-alloc thereafter)
        var modelTable = world.Table<RenderModelData>();
        var modelValues = modelTable.Values;
        var modelEntities = modelTable.Entities;
        var animTable = world.Table<AnimatorData>();

        if (renderer is null)
        {
            if (_sceneOverride is null)
            {
                return;
            }

            for (int i = 0; i < modelValues.Length; i++)
            {
                EntityId id = modelEntities[i];
                Matrix4x4 worldMatrix = GetRenderWorldMatrix(transforms, offsetTable, id);
                if (_modelBindings.TryGetValue(id.SlotIndex, out ModelBinding existing) && existing.Generation == id.Generation)
                {
                    uint[] existingIds = existing.InstanceIds;
                    for (int p = 0; p < existingIds.Length; p++)
                    {
                        scene.UpdateTransform(existingIds[p], worldMatrix);
                    }
                    continue;
                }
                uint instId = scene.AddInstance(default, default, in worldMatrix);
                _modelBindings[id.SlotIndex] = new ModelBinding(id.Generation, [instId]);
            }
            return;
        }

        for (int i = 0; i < modelValues.Length; i++)
        {
            ref var m = ref modelValues[i];
            EntityId id = modelEntities[i];
            Matrix4x4 worldMatrix = GetRenderWorldMatrix(transforms, offsetTable, id);

            if (!_modelBindings.TryGetValue(id.SlotIndex, out ModelBinding binding) || binding.Generation != id.Generation)
            {
                uint[]? instanceIds = RegisterModelInScene(world, renderer, id, m, animTable, worldMatrix);
                if (instanceIds is not null)
                {
                    _modelBindings[id.SlotIndex] = new ModelBinding(id.Generation, instanceIds);
                }
                continue;
            }

            uint[] boundInstances = binding.InstanceIds;
            for (int p = 0; p < boundInstances.Length; p++)
            {
                renderer.Scene.UpdateTransform(boundInstances[p], worldMatrix);
            }
        }
    }

    private static Matrix4x4 GetRenderWorldMatrix(
        TransformStorage transforms,
        ComponentTable<RenderPoseOffset> offsetTable,
        EntityId id)
    {
        Matrix4x4 worldMatrix = transforms.GetWorldMatrix(id.SlotIndex);
        if (!offsetTable.Has(id))
        {
            return worldMatrix;
        }

        ref readonly RenderPoseOffset offset = ref offsetTable.GetReadOnlyRef(id);
        Vector3 translation = worldMatrix.Translation;
        if (offset.RotationOffset.LengthSquared() > 1e-6f && offset.RotationOffset != Quaternion.Identity)
        {
            worldMatrix.Translation = Vector3.Zero;
            worldMatrix *= Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(offset.RotationOffset));
        }

        worldMatrix.Translation = translation + offset.PositionOffset;
        return worldMatrix;
    }

    private static uint[]? RegisterModelInScene(
        EntityWorld world,
        RendererSubsystem renderer,
        EntityId entityId,
        in RenderModelData data,
        ComponentTable<AnimatorData> animTable,
        in Matrix4x4 worldMatrix)
    {
        var content = world.Services.GetRequiredService<IContentManager>();
        if (!content.TryGetModel(data.Model, out var model) || model is null)
        {
            return null;
        }

        DeformationHandle def = animTable.Has(entityId)
            ? animTable.GetReadOnlyRef(entityId).Handle
            : DeformationHandle.None;

        if (model.Primitives.Length > 0)
        {
            var instanceIds = new uint[model.Primitives.Length];
            for (int p = 0; p < model.Primitives.Length; p++)
            {
                var prim = model.Primitives[p];
                instanceIds[p] = renderer.Scene.AddInstance(prim.Mesh, prim.Material, worldMatrix, def, data.LodBias);
            }
            return instanceIds;
        }

        if (model.Meshes.Length > 0 && model.Materials.Length > 0)
        {
            return [renderer.Scene.AddInstance(model.Meshes[0], model.Materials[0], worldMatrix, def, data.LodBias)];
        }

        return [];
    }
}
