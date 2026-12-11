using System.Numerics;
using Aibou.Abstractions;
using Aibou.Content;
using Aibou.Rendering;
using Aibou.World.Components;

namespace Aibou.World.Systems;

/// <summary>
/// Synchronizes unmanaged <see cref="CameraData"/>, <see cref="DirectionalLightData"/>, and <see cref="RenderModelData"/> tables to <see cref="RenderScene"/> in batch during <see cref="TickPhase.RenderSync"/>.
/// </summary>
public sealed class RenderSyncSystem : IWorldSystem
{
    private readonly List<uint[]?> _modelBindings = [];
    private readonly Stack<int> _freeBindingSlots = new();
    private readonly RenderScene? _sceneOverride;
    private RendererSubsystem? _renderer;
    private EntityWorld? _attachedWorld;

    public RenderSyncSystem(RenderScene? sceneOverride = null)
    {
        _sceneOverride = sceneOverride;
    }

    public TickPhase Phase => TickPhase.RenderSync;

    public void ConfigureAccess(SystemAccessDescriptor access)
    {
        access.Read<Transform3DAccess>()
              .Read<CameraData>()
              .Read<DirectionalLightData>()
              .Write<RenderModelData>()
              .Read<AnimatorData>();
    }

    internal void Attach(EntityWorld world)
    {
        _attachedWorld = world;
        _renderer = world.Renderer;
        world.Table<RenderModelData>().Removed = OnRenderModelRemoved;
    }

    private void OnRenderModelRemoved(EntityId entity, ref RenderModelData data)
    {
        int slot = data.BindingSlot;
        if (slot < 0 || slot >= _modelBindings.Count) return;

        uint[]? instanceIds = _modelBindings[slot];
        if (instanceIds is not null)
        {
            var scene = _sceneOverride ?? _renderer?.Scene;
            if (scene is not null)
            {
                for (int i = 0; i < instanceIds.Length; i++)
                {
                    scene.RemoveInstance(instanceIds[i]);
                }
            }
            _modelBindings[slot] = null;
            _freeBindingSlots.Push(slot);
        }
        data.BindingSlot = -1;
    }

    public void Execute(EntityWorld world, float deltaTime)
    {
        if (!ReferenceEquals(_attachedWorld, world))
        {
            Attach(world);
        }

        var renderer = world.Renderer;
        var scene = _sceneOverride ?? renderer?.Scene;
        if (scene is null) return;
        _renderer = renderer;

        var transforms = world.Transforms;

        // 1. Sync primary camera
        var camTable = world.Table<CameraData>();
        var camValues = camTable.Values;
        var camEntities = camTable.Entities;
        for (int i = 0; i < camValues.Length; i++)
        {
            if (camValues[i].IsPrimary == 0) continue;
            ref var cam = ref scene.Camera;
            Matrix4x4 worldMatrix = transforms.GetWorldMatrix(camEntities[i].SlotIndex);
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
        var lightValues = lightTable.Values;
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
            if (_sceneOverride is null) return;
            for (int i = 0; i < modelValues.Length; i++)
            {
                ref var m = ref modelValues[i];
                if (m.BindingSlot >= 0) continue;
                Matrix4x4 worldMatrix = transforms.GetWorldMatrix(modelEntities[i].SlotIndex);
                uint instId = scene.AddInstance(default, default, in worldMatrix);
                m.BindingSlot = AllocateBindingSlot([instId]);
            }
            return;
        }

        for (int i = 0; i < modelValues.Length; i++)
        {
            ref var m = ref modelValues[i];
            EntityId id = modelEntities[i];
            Matrix4x4 worldMatrix = transforms.GetWorldMatrix(id.SlotIndex);

            if (m.BindingSlot < 0)
            {
                m.BindingSlot = RegisterModelInScene(world, renderer, id, m, animTable, worldMatrix);
                continue;
            }

            uint[]? instanceIds = _modelBindings[m.BindingSlot];
            if (instanceIds is null) continue;
            for (int p = 0; p < instanceIds.Length; p++)
            {
                renderer.Scene.UpdateTransform(instanceIds[p], worldMatrix);
            }
        }
    }

    private int RegisterModelInScene(
        EntityWorld world,
        RendererSubsystem renderer,
        EntityId entityId,
        in RenderModelData data,
        ComponentTable<AnimatorData> animTable,
        in Matrix4x4 worldMatrix)
    {
        var content = world.Services.GetRequiredService<IContentManager>();
        if (!content.TryGetModel(data.Model, out var model) || model is null)
            return -1;

        DeformationHandle def = animTable.Has(entityId)
            ? animTable.GetRef(entityId).Handle
            : DeformationHandle.None;

        uint[] instanceIds;
        if (model.Primitives.Length > 0)
        {
            instanceIds = new uint[model.Primitives.Length];
            for (int p = 0; p < model.Primitives.Length; p++)
            {
                var prim = model.Primitives[p];
                instanceIds[p] = renderer.Scene.AddInstance(prim.Mesh, prim.Material, worldMatrix, def, data.LodBias);
            }
        }
        else if (model.Meshes.Length > 0 && model.Materials.Length > 0)
        {
            instanceIds = [renderer.Scene.AddInstance(model.Meshes[0], model.Materials[0], worldMatrix, def, data.LodBias)];
        }
        else
        {
            instanceIds = [];
        }

        return AllocateBindingSlot(instanceIds);
    }

    private int AllocateBindingSlot(uint[] instanceIds)
    {
        if (_freeBindingSlots.Count > 0)
        {
            int reusedSlot = _freeBindingSlots.Pop();
            _modelBindings[reusedSlot] = instanceIds;
            return reusedSlot;
        }

        int slot = _modelBindings.Count;
        _modelBindings.Add(instanceIds);
        return slot;
    }
}
