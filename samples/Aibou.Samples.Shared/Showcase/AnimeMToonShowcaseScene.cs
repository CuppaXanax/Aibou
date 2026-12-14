using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering;
using Aibou.World;
using Aibou.World.Components;

namespace Aibou.Samples.Shared.Showcase;

/// <summary>
/// Stylized anime / MToon showcase: renders <c>Seed-san.vrm</c> when available via <see cref="ContentManager"/>,
/// or an articulated <see cref="MaterialShadingModel.MToon"/> stylized character bust with toon ramp, rim light, and outlines.
/// </summary>
public sealed class AnimeMToonShowcaseScene : IShowcaseScene
{
    private readonly List<uint> _staticInstances = [];
    private readonly List<(uint InstanceId, Vector3 BasePos, Vector3 Scale, float BobAmp, float Phase)> _totemParts = [];
    private EntityId _vrmEntity;
    private bool _hasVrmEntity;
    private Task<AssetHandle<AibouModel>>? _vrmLoadTask;
    private string? _loadedVrmUri;
    private AssetHandle<AibouModel> _cachedVrmModel;

    private bool _assetsInitialized;
    private AssetHandle<AibouMesh> _sphereMesh;
    private AssetHandle<AibouMesh> _boxMesh;
    private AssetHandle<AibouMesh> _cylinderMesh;
    private AssetHandle<AibouMaterial> _pedestalMat;
    private AssetHandle<AibouMaterial> _skinToonMat;
    private AssetHandle<AibouMaterial> _hairToonMat;
    private AssetHandle<AibouMaterial> _outfitToonMat;
    private AssetHandle<AibouMaterial> _accentToonMat;

    private float _simTime;
    private int _moodIndex;

    public string Id => "anime-mtoon";
    public string DisplayName => _hasVrmEntity ? "Anime / Seed-san (VRM)" : "Anime / MToon";
    public int ActiveEntityCount => _staticInstances.Count + _totemParts.Count + (_hasVrmEntity ? 1 : 0);

    public void Enter(ShowcaseContext ctx)
    {
        EnsureAssets(ctx.Content);
        _simTime = 0f;

        var scene = ctx.Renderer.Scene;
        scene.Tonemap = TonemapMode.Aces;
        scene.Exposure = 0.92f;
        scene.BloomThreshold = 1.65f;
        scene.BloomIntensity = 0.06f;
        scene.Sky.Turbidity = 2.0f;
        scene.Sky.IblIntensity = 0.60f;
        ApplyMoodLighting(ctx);

        // Stylized MToon pedestal
        var pedWorld = Matrix4x4.CreateTranslation(0f, -0.15f, 0f);
        _staticInstances.Add(scene.AddInstance(_cylinderMesh, _pedestalMat, in pedWorld));

        TryStartOrSpawnVrm(ctx);
        if (!_hasVrmEntity)
            SpawnStylizedTotem(ctx);

        ctx.SetCameraPreset(new Vector3(0f, 1.05f, 0f), yaw: 0.25f, pitch: 0.14f, distance: 3.6f);
    }

    public void Update(ShowcaseContext ctx, float dt)
    {
        if (!ctx.Paused)
            _simTime += dt;

        // Check if a VRM URI became available after entering or finished loading asynchronously
        if (!_hasVrmEntity)
            TryStartOrSpawnVrm(ctx);

        if (_hasVrmEntity && ctx.World.IsAlive(_vrmEntity))
        {
            int slot = _vrmEntity.SlotIndex;
            ctx.World.Transforms.GetRotationRef(slot) = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Sin(_simTime * 0.6f) * 0.35f);
            ctx.World.Transforms.MarkDirty(slot);
        }
        else if (_totemParts.Count > 0)
        {
            var scene = ctx.Renderer.Scene;
            float sway = MathF.Sin(_simTime * 1.1f) * 0.22f;
            for (int i = 0; i < _totemParts.Count; i++)
            {
                var (id, basePos, scale, bobAmp, phase) = _totemParts[i];
                float y = basePos.Y + MathF.Sin(_simTime * 2.1f + phase) * bobAmp;
                var world = Matrix4x4.CreateScale(scale) *
                            Matrix4x4.CreateRotationY(sway + phase * 0.15f) *
                            Matrix4x4.CreateTranslation(basePos.X, y, basePos.Z);
                scene.UpdateTransform(id, in world);
            }
        }
    }

    public void TriggerPrimaryAction(ShowcaseContext ctx)
    {
        _moodIndex = (_moodIndex + 1) % 3;
        ApplyMoodLighting(ctx);
    }

    public void Exit(ShowcaseContext ctx)
    {
        var scene = ctx.Renderer.Scene;
        for (int i = 0; i < _staticInstances.Count; i++)
            scene.RemoveInstance(_staticInstances[i]);
        _staticInstances.Clear();

        ClearTotem(scene);

        if (_hasVrmEntity && ctx.World.IsAlive(_vrmEntity))
            ctx.World.Despawn(_vrmEntity);
        _hasVrmEntity = false;
        _vrmEntity = default;

        scene.PointLightCount = 0;
        scene.SpotLightCount = 0;
    }

    private void TryStartOrSpawnVrm(ShowcaseContext ctx)
    {
        string? uri = ctx.VrmAssetUri;
        if (string.IsNullOrWhiteSpace(uri))
            return;

        if (_cachedVrmModel.IsValid && string.Equals(_loadedVrmUri, uri, StringComparison.OrdinalIgnoreCase))
        {
            SpawnVrmModel(ctx, _cachedVrmModel);
            return;
        }

        if (_vrmLoadTask is null || !string.Equals(_loadedVrmUri, uri, StringComparison.OrdinalIgnoreCase))
        {
            _loadedVrmUri = uri;
            _vrmLoadTask = ctx.Content.LoadModelAsync(uri);
        }

        if (_vrmLoadTask.IsCompleted)
        {
            if (_vrmLoadTask.IsCompletedSuccessfully)
            {
                _cachedVrmModel = _vrmLoadTask.Result;
                SpawnVrmModel(ctx, _cachedVrmModel);
            }
            else
            {
                // Keep fallback stylized MToon bust active if VRM load fails
                _vrmLoadTask = null;
                _loadedVrmUri = null;
            }
        }
    }

    private void SpawnVrmModel(ShowcaseContext ctx, AssetHandle<AibouModel> handle)
    {
        ClearTotem(ctx.Renderer.Scene);
        var avatar = ctx.World.Spawn("SeedSan_Showcase");
        avatar.Position = Vector3.Zero;
        avatar.Scale = Vector3.One;
        avatar.Set(RenderModelData.Create(handle, lodBias: 0.25f));
        _vrmEntity = avatar.Id;
        _hasVrmEntity = true;

        if (ctx.Content.TryGetModel(handle, out var model) && model is not null)
        {
            var center = model.Bounds.Center;
            float radius = System.Math.Max(0.45f, model.Bounds.Extents.Length());
            ctx.SetCameraPreset(center + new Vector3(0f, radius * 0.05f, 0f), yaw: 0.25f, pitch: 0.10f, distance: radius * 2.25f);
        }
    }

    private void SpawnStylizedTotem(ShowcaseContext ctx)
    {
        var scene = ctx.Renderer.Scene;
        ClearTotem(scene);

        void AddPart(AssetHandle<AibouMesh> mesh, AssetHandle<AibouMaterial> mat, Vector3 pos, Vector3 scale, float bobAmp, float phase)
        {
            var m = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(pos);
            uint id = scene.AddInstance(mesh, mat, in m);
            _totemParts.Add((id, pos, scale, bobAmp, phase));
        }

        // Torso & collar
        AddPart(_cylinderMesh, _outfitToonMat, new(0f, 0.72f, 0f), new(0.32f, 2.6f, 0.24f), 0.02f, 0f);
        // Head
        AddPart(_sphereMesh, _skinToonMat, new(0f, 1.48f, 0f), new(0.42f, 0.45f, 0.40f), 0.03f, 0.3f);
        // Hair crown & twin bangs
        AddPart(_sphereMesh, _hairToonMat, new(0f, 1.62f, -0.06f), new(0.48f, 0.40f, 0.46f), 0.03f, 0.3f);
        AddPart(_boxMesh, _hairToonMat, new(-0.36f, 1.24f, 0.04f), new(0.16f, 0.56f, 0.18f), 0.04f, 0.8f);
        AddPart(_boxMesh, _hairToonMat, new(0.36f, 1.24f, 0.04f), new(0.16f, 0.56f, 0.18f), 0.04f, 1.4f);
        // Floating stylized shoulder charms & halo
        AddPart(_sphereMesh, _accentToonMat, new(-0.78f, 1.05f, 0f), new(0.18f, 0.18f, 0.18f), 0.10f, 0.0f);
        AddPart(_sphereMesh, _accentToonMat, new(0.78f, 1.05f, 0f), new(0.18f, 0.18f, 0.18f), 0.10f, MathF.PI);
        AddPart(_cylinderMesh, _accentToonMat, new(0f, 2.12f, 0f), new(0.38f, 0.16f, 0.38f), 0.06f, 2.1f);
    }

    private void ClearTotem(RenderScene scene)
    {
        for (int i = 0; i < _totemParts.Count; i++)
            scene.RemoveInstance(_totemParts[i].InstanceId);
        _totemParts.Clear();
    }

    private void ApplyMoodLighting(ShowcaseContext ctx)
    {
        var scene = ctx.Renderer.Scene;
        if (_moodIndex == 0)
        {
            scene.SunLight.Direction = Vector3.Normalize(new Vector3(-0.45f, -0.65f, -0.60f));
            scene.SunLight.Color = new Vector3(1.0f, 0.96f, 0.92f);
            scene.SunLight.Intensity = 2.8f;
            scene.PointLights[0] = new PointLight { Position = new(-2.2f, 1.8f, -1.5f), Range = 9f, Color = new(0.45f, 0.80f, 1.0f), Intensity = 4.2f };
        }
        else if (_moodIndex == 1)
        {
            scene.SunLight.Direction = Vector3.Normalize(new Vector3(0.60f, -0.45f, -0.65f));
            scene.SunLight.Color = new Vector3(1.0f, 0.72f, 0.55f);
            scene.SunLight.Intensity = 3.1f;
            scene.PointLights[0] = new PointLight { Position = new(2.2f, 1.7f, -1.4f), Range = 9f, Color = new(1.0f, 0.42f, 0.72f), Intensity = 4.8f };
        }
        else
        {
            scene.SunLight.Direction = Vector3.Normalize(new Vector3(-0.25f, -0.75f, 0.60f));
            scene.SunLight.Color = new Vector3(0.75f, 0.85f, 1.0f);
            scene.SunLight.Intensity = 2.4f;
            scene.PointLights[0] = new PointLight { Position = new(0f, 2.2f, 1.8f), Range = 9f, Color = new(0.50f, 1.0f, 0.78f), Intensity = 4.5f };
        }
        scene.SunLight.CastsShadows = true;
        scene.PointLightCount = 1;
        scene.SpotLightCount = 0;
    }

    private void EnsureAssets(ContentManager content)
    {
        if (_assetsInitialized) return;
        _assetsInitialized = true;

        _sphereMesh = content.RegisterMesh(ShowcaseMeshFactory.CreateSphereMesh("Showcase_MToonSphere", 1f, rings: 24, slices: 32));
        _boxMesh = content.RegisterMesh(ShowcaseMeshFactory.CreateBoxMesh("Showcase_MToonBox", 1f, 1f, 1f));
        _cylinderMesh = content.RegisterMesh(ShowcaseMeshFactory.CreateCylinderMesh("Showcase_MToonPedestal", 1.55f, 0.30f, 36));

        static AibouMaterial CreateMToon(string name, Vector4 lit, Vector4 shade, Vector4 rim, float outlineWidth = 0.012f)
        {
            var m = new AibouMaterial { Name = name, ShadingModel = MaterialShadingModel.MToon };
            m.SetVector(MaterialParameterNames.BaseColor, lit);
            m.SetVector(MaterialParameterNames.ShadeColor, shade);
            m.SetScalar(MaterialParameterNames.ShadeShift, -0.05f);
            m.SetScalar(MaterialParameterNames.Toony, 0.85f);
            m.SetVector(MaterialParameterNames.RimColor, rim);
            m.SetScalar(MaterialParameterNames.RimPower, 3.2f);
            m.SetScalar(MaterialParameterNames.OutlineWidth, outlineWidth);
            m.SetVector(MaterialParameterNames.OutlineColor, new Vector4(0.08f, 0.06f, 0.14f, 1f));
            return m;
        }

        _pedestalMat = content.RegisterMaterial(CreateMToon("Showcase_MToonPedestalMat",
            new(0.24f, 0.28f, 0.38f, 1f), new(0.11f, 0.13f, 0.22f, 1f), new(0.35f, 0.72f, 1.0f, 1f), outlineWidth: 0.008f));
        _skinToonMat = content.RegisterMaterial(CreateMToon("Showcase_MToonSkin",
            new(1.0f, 0.88f, 0.80f, 1f), new(0.86f, 0.64f, 0.62f, 1f), new(1.0f, 0.90f, 0.85f, 1f)));
        _hairToonMat = content.RegisterMaterial(CreateMToon("Showcase_MToonHair",
            new(0.24f, 0.48f, 0.92f, 1f), new(0.10f, 0.18f, 0.48f, 1f), new(0.65f, 0.90f, 1.0f, 1f)));
        _outfitToonMat = content.RegisterMaterial(CreateMToon("Showcase_MToonOutfit",
            new(0.95f, 0.96f, 1.0f, 1f), new(0.55f, 0.62f, 0.80f, 1f), new(0.75f, 0.85f, 1.0f, 1f)));
        _accentToonMat = content.RegisterMaterial(CreateMToon("Showcase_MToonAccent",
            new(1.0f, 0.42f, 0.68f, 1f), new(0.62f, 0.16f, 0.42f, 1f), new(1.0f, 0.85f, 0.95f, 1f)));
    }
}
