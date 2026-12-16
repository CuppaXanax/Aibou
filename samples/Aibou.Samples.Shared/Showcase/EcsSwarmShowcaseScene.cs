using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering;

namespace Aibou.Samples.Shared.Showcase;

/// <summary>
/// 1,024-entity <see cref="Aibou.World.EntityWorld"/> Structure-of-Arrays ECS swarm rendered through the real
/// <see cref="RendererSubsystem"/> PBR pipeline with Wave, Vortex, and 3-Arm Galaxy formations.
/// </summary>
public sealed class EcsSwarmShowcaseScene : IShowcaseScene
{
    private static readonly string[] FormationNames = ["Wave", "Vortex", "Galaxy"];

    private SwarmSimulationSystem? _swarm;
    private uint[] _instanceIds = [];

    private bool _assetsInitialized;
    private AssetHandle<AibouMesh> _cubeMesh;
    private AssetHandle<AibouMaterial>[] _paletteMats = [];

    public string Id => "ecs-swarm";
    public string DisplayName => _swarm is null ? "ECS Swarm" : $"ECS Swarm ({FormationNames[_swarm.Pattern % 3]})";
    public int ActiveEntityCount => _instanceIds.Length;

    public void Enter(ShowcaseContext ctx)
    {
        EnsureAssets(ctx.Content);

        var scene = ctx.Renderer.Scene;
        scene.Tonemap = TonemapMode.Aces;
        scene.Exposure = 1.15f;
        scene.BloomThreshold = 0.95f;
        scene.BloomIntensity = 0.28f;
        scene.Sky.Turbidity = 2.2f;
        scene.Sky.IblIntensity = 1.15f;

        scene.SunLight.Direction = Vector3.Normalize(new Vector3(-0.5f, -0.75f, -0.45f));
        scene.SunLight.Color = new Vector3(1.0f, 0.95f, 0.88f);
        scene.SunLight.Intensity = 2.8f;
        scene.SunLight.CastsShadows = false;
        scene.PointLightCount = 0;
        scene.SpotLightCount = 0;

        if (_swarm is null)
        {
            _swarm = new SwarmSimulationSystem();
            _swarm.SpawnSwarm(ctx.World);
        }

        _swarm.Paused = ctx.Paused;
        int visibleCount = SwarmSimulationSystem.EntityCount;
        _instanceIds = new uint[visibleCount];
        for (int i = 0; i < _instanceIds.Length; i++)
        {
            var ident = Matrix4x4.Identity;
            _instanceIds[i] = scene.AddInstance(_cubeMesh, _paletteMats[i % _paletteMats.Length], in ident);
        }

        SyncSwarmTransforms(ctx);
        ctx.SetCameraPreset(Vector3.Zero, yaw: 0.55f, pitch: 0.42f, distance: 26.0f);
    }

    public void Update(ShowcaseContext ctx, float dt)
    {
        if (_swarm is null)
        {
            return;
        }

        _swarm.Paused = ctx.Paused;
        _swarm.Execute(ctx.World, dt);
        SyncSwarmTransforms(ctx);
    }

    public void TriggerPrimaryAction(ShowcaseContext ctx)
    {
        if (_swarm is not null)
        {
            _swarm.Pattern = (_swarm.Pattern + 1) % 3;
        }
    }

    public void Exit(ShowcaseContext ctx)
    {
        var scene = ctx.Renderer.Scene;
        for (int i = 0; i < _instanceIds.Length; i++)
        {
            scene.RemoveInstance(_instanceIds[i]);
        }

        _instanceIds = [];
    }

    private void SyncSwarmTransforms(ShowcaseContext ctx)
    {
        if (_swarm is null)
        {
            return;
        }

        var transforms = ctx.World.Transforms;
        transforms.PropagateWorldMatrices();
        var entities = _swarm.Entities;
        var scene = ctx.Renderer.Scene;

        for (int i = 0; i < _instanceIds.Length; i++)
        {
            Matrix4x4 m = transforms.GetWorldMatrix(entities[i].SlotIndex);
            scene.UpdateTransform(_instanceIds[i], in m);
        }
    }

    private void EnsureAssets(ContentManager content)
    {
        if (_assetsInitialized)
        {
            return;
        }

        _assetsInitialized = true;

        _cubeMesh = content.RegisterMesh(ShowcaseMeshFactory.CreateBoxMesh("Showcase_SwarmCube", 1.2f, 1.2f, 1.2f));

        const int paletteSize = 16;
        _paletteMats = new AssetHandle<AibouMaterial>[paletteSize];
        for (int i = 0; i < paletteSize; i++)
        {
            Vector3 col = ShowcaseMeshFactory.HsvToRgb((float)i / paletteSize, 0.78f, 0.95f);
            var mat = new AibouMaterial { Name = $"Showcase_SwarmMat_{i}", ShadingModel = MaterialShadingModel.PbrMetallicRoughness };
            mat.SetVector(MaterialParameterNames.BaseColor, new Vector4(col, 1f));
            mat.SetScalar(MaterialParameterNames.Metallic, 0.62f);
            mat.SetScalar(MaterialParameterNames.Roughness, 0.28f);
            _paletteMats[i] = content.RegisterMaterial(mat);
        }
    }
}
