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
    private readonly List<uint[]> _modelBindings = [];

    public TickPhase Phase => TickPhase.RenderSync;

    public void Execute(World world, float deltaTime)
    {
        var renderer = world.Renderer;
        if (renderer is null) return;

        var transforms = world.Transforms;

        // 1. Sync primary camera
        var camTable = world.Table<CameraData>();
        var camValues = camTable.Values;
        var camEntities = camTable.Entities;
        for (int i = 0; i < camValues.Length; i++)
        {
            if (camValues[i].IsPrimary == 0) continue;
            ref readonly var node = ref transforms.GetNodeBySlotRef(camEntities[i].SlotIndex);
            ref var cam = ref renderer.Scene.Camera;
            cam.Position = node.WorldMatrix.Translation;
            cam.Target = camValues[i].LookAtTarget;
            cam.FovYRadians = camValues[i].FovYRadians;
            break;
        }

        // 2. Sync primary directional light
        var lightTable = world.Table<DirectionalLightData>();
        var lightValues = lightTable.Values;
        if (lightValues.Length > 0)
        {
            ref var sun = ref renderer.Scene.SunLight;
            sun.Direction = lightValues[0].Direction;
            sun.Color = lightValues[0].Color;
            sun.Intensity = lightValues[0].Intensity;
        }

        // 3. Sync renderable models (lazily registering primitives on first frame, zero-alloc thereafter)
        var modelTable = world.Table<RenderModelData>();
        var modelValues = modelTable.Values;
        var modelEntities = modelTable.Entities;
        var animTable = world.Table<AnimatorData>();

        for (int i = 0; i < modelValues.Length; i++)
        {
            ref var m = ref modelValues[i];
            EntityId id = modelEntities[i];
            Matrix4x4 worldMatrix = transforms.GetNodeBySlotRef(id.SlotIndex).WorldMatrix;

            if (m.BindingSlot < 0)
            {
                m.BindingSlot = RegisterModelInScene(world, renderer, id, m, animTable, worldMatrix);
                continue;
            }

            uint[] instanceIds = _modelBindings[m.BindingSlot];
            for (int p = 0; p < instanceIds.Length; p++)
            {
                renderer.Scene.UpdateTransform(instanceIds[p], worldMatrix);
            }
        }
    }

    private int RegisterModelInScene(
        World world,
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

        int slot = _modelBindings.Count;
        _modelBindings.Add(instanceIds);
        return slot;
    }
}
