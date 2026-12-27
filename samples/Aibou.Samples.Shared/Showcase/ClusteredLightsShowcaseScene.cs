using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering;

namespace Aibou.Samples.Shared.Showcase;

/// <summary>
/// Brushed-steel pillared PBR gallery illuminated by dynamic orbiting point lights, sweeping spotlights,
/// bright emissive light-orb spheres, ACES tonemapping, and HDR Bloom.
/// </summary>
public sealed class ClusteredLightsShowcaseScene : IShowcaseScene
{
    private readonly record struct LightOrbit(float Radius, float Angle, float Speed, float Height, float BobPhase, Vector3 Color, float Range);

    private readonly List<uint> _staticInstances = [];
    private uint[] _orbInstances = [];
    private LightOrbit[] _orbits = [];

    private bool _assetsInitialized;
    private AssetHandle<AibouMesh> _floorMesh;
    private AssetHandle<AibouMesh> _pillarMesh;
    private AssetHandle<AibouMesh> _centerMesh;
    private AssetHandle<AibouMesh> _orbMesh;
    private AssetHandle<AibouMaterial> _floorMat;
    private AssetHandle<AibouMaterial> _pillarMat;
    private AssetHandle<AibouMaterial> _centerMat;
    private AssetHandle<AibouMaterial>[] _orbMats = [];

    private float _simTime;
    private float _hueShift;
    private float _speedBoost = 1f;
    private int _pointLightCount;

    public string Id => "clustered-lights";
    public string DisplayName => "Clustered Lights";
    public int ActiveEntityCount => _staticInstances.Count + _orbInstances.Length;

    public void Enter(ShowcaseContext ctx)
    {
        EnsureAssets(ctx.Content);
        _simTime = 0f;
        _speedBoost = 1f;

        bool hasComputeClustering = ctx.Renderer.RHIDevice.Capabilities.ShaderModelMajor >= 6 &&
                                    ctx.Renderer.Options.EnableClusteredLighting;
        _pointLightCount = hasComputeClustering ? 192 : 48;
        int orbCount = System.Math.Min(64, _pointLightCount);

        var scene = ctx.Renderer.Scene;
        scene.Tonemap = TonemapMode.Aces;
        scene.Exposure = 1.2f;
        scene.BloomThreshold = 0.85f;
        scene.BloomIntensity = 0.38f;
        scene.Sky.IblIntensity = 0.35f;

        scene.SunLight.Direction = Vector3.Normalize(new Vector3(-0.4f, -0.8f, -0.45f));
        scene.SunLight.Color = new Vector3(0.35f, 0.48f, 0.78f);
        scene.SunLight.Intensity = 0.22f;
        scene.SunLight.CastsShadows = true;

        var floorWorld = Matrix4x4.CreateTranslation(0f, -0.2f, 0f);
        _staticInstances.Add(scene.AddInstance(_floorMesh, _floorMat, in floorWorld));

        var centerWorld = Matrix4x4.CreateTranslation(0f, 1.4f, 0f);
        _staticInstances.Add(scene.AddInstance(_centerMesh, _centerMat, in centerWorld));

        for (int i = 0; i < 16; i++)
        {
            float a = i * (MathF.PI * 2f / 16f);
            float r = (i % 2 == 0) ? 5.5f : 10.5f;
            var m = Matrix4x4.CreateTranslation(MathF.Cos(a) * r, 2.25f, MathF.Sin(a) * r);
            _staticInstances.Add(scene.AddInstance(_pillarMesh, _pillarMat, in m));
        }

        var rng = new Random(42);
        _orbits = new LightOrbit[_pointLightCount];
        _orbInstances = new uint[orbCount];
        for (int i = 0; i < _pointLightCount; i++)
        {
            float hue = (float)i / _pointLightCount;
            Vector3 col = ShowcaseMeshFactory.HsvToRgb(hue, 0.88f, 1.0f);
            float radius = 2.0f + (float)Math.Pow(rng.NextDouble(), 0.7) * 12.5f;
            float angle = (float)(rng.NextDouble() * Math.PI * 2.0);
            float speed = (rng.Next(2) == 0 ? 1f : -1f) * (0.35f + (float)rng.NextDouble() * 0.7f) / MathF.Max(radius * 0.35f, 0.8f);
            float height = 0.55f + (float)rng.NextDouble() * 3.6f;
            float bobPhase = (float)(rng.NextDouble() * Math.PI * 2.0);
            float range = 4.0f + (float)rng.NextDouble() * 3.2f;
            _orbits[i] = new LightOrbit(radius, angle, speed, height, bobPhase, col, range);

            if (i < orbCount)
            {
                var ident = Matrix4x4.Identity;
                _orbInstances[i] = scene.AddInstance(_orbMesh, _orbMats[i % _orbMats.Length], in ident);
            }
        }

        ctx.SetCameraPreset(new Vector3(0f, 1.5f, 0f), yaw: 0.45f, pitch: 0.38f, distance: 16.5f);
        UpdateLights(ctx);
    }

    public void Update(ShowcaseContext ctx, float dt)
    {
        if (!ctx.Paused)
        {
            _simTime += dt * _speedBoost;
            _speedBoost = MathF.Max(1f, _speedBoost - dt * 1.8f);
        }

        UpdateLights(ctx);
    }

    public void TriggerPrimaryAction(ShowcaseContext ctx)
    {
        _hueShift = (_hueShift + 0.22f) % 1f;
        _speedBoost = 3.2f;
    }

    public void Exit(ShowcaseContext ctx)
    {
        var scene = ctx.Renderer.Scene;
        for (int i = 0; i < _staticInstances.Count; i++)
        {
            scene.RemoveInstance(_staticInstances[i]);
        }

        _staticInstances.Clear();

        for (int i = 0; i < _orbInstances.Length; i++)
        {
            scene.RemoveInstance(_orbInstances[i]);
        }

        _orbInstances = [];

        scene.PointLightCount = 0;
        scene.SpotLightCount = 0;
    }

    private void UpdateLights(ShowcaseContext ctx)
    {
        var scene = ctx.Renderer.Scene;
        scene.PointLightCount = _pointLightCount;
        for (int i = 0; i < _pointLightCount; i++)
        {
            ref readonly var o = ref _orbits[i];
            float a = o.Angle + _simTime * o.Speed;
            float y = o.Height + MathF.Sin(_simTime * 2.2f + o.BobPhase) * 0.35f;
            var pos = new Vector3(MathF.Cos(a) * o.Radius, y, MathF.Sin(a) * o.Radius);
            Vector3 color = _hueShift > 0.001f
                ? ShowcaseMeshFactory.HsvToRgb(((float)i / _pointLightCount + _hueShift) % 1f, 0.88f, 1.0f)
                : o.Color;

            scene.PointLights[i] = new PointLight
            {
                Position = pos,
                Color = color,
                Intensity = 6.5f,
                Range = o.Range
            };

            if (i < _orbInstances.Length)
            {
                var m = Matrix4x4.CreateTranslation(pos);
                scene.UpdateTransform(_orbInstances[i], in m);
            }
        }

        int spotCount = System.Math.Min(4, System.Math.Max(ctx.Renderer.Options.MaxShadowedSpotLights, 2));
        scene.SpotLightCount = spotCount;
        ReadOnlySpan<Vector3> spotColors =
        [
            new(1.0f, 0.92f, 0.78f),
            new(0.45f, 0.85f, 1.0f),
            new(1.0f, 0.45f, 0.75f),
            new(0.55f, 1.0f, 0.65f)
        ];
        for (int s = 0; s < spotCount; s++)
        {
            float sa = _simTime * 0.45f + s * (MathF.PI * 0.5f);
            var sp = new Vector3(MathF.Cos(sa) * 12.5f, 6.2f, MathF.Sin(sa) * 12.5f);
            var aim = new Vector3(MathF.Cos(sa + MathF.PI) * 2.0f, 0.9f, MathF.Sin(sa + MathF.PI) * 2.0f);
            var spot = SpotLight.Create(sp, aim - sp, 28.0f, 0.24f, 0.48f, spotColors[s % spotColors.Length], 38.0f);
            spot.CastShadows = ctx.Renderer.Options.MaxShadowedSpotLights > 0;
            scene.SpotLights[s] = spot;
        }
    }

    private void EnsureAssets(ContentManager content)
    {
        if (_assetsInitialized)
        {
            return;
        }

        _assetsInitialized = true;

        _floorMesh = content.RegisterMesh(ShowcaseMeshFactory.CreateBoxMesh("Showcase_GalleryFloor", 34f, 0.4f, 34f));
        _pillarMesh = content.RegisterMesh(ShowcaseMeshFactory.CreateCylinderMesh("Showcase_GalleryPillar", 0.42f, 4.5f, 20));
        _centerMesh = content.RegisterMesh(ShowcaseMeshFactory.CreateSphereMesh("Showcase_ChromeSculpture", 1.35f, 24, 36));
        _orbMesh = content.RegisterMesh(ShowcaseMeshFactory.CreateSphereMesh("Showcase_LightOrb", 0.14f, 10, 14));

        var floorMat = new AibouMaterial { Name = "Showcase_DarkSlate", ShadingModel = MaterialShadingModel.PbrMetallicRoughness };
        floorMat.SetVector(MaterialParameterNames.BaseColor, new Vector4(0.18f, 0.20f, 0.25f, 1f));
        floorMat.SetScalar(MaterialParameterNames.Metallic, 0.28f);
        floorMat.SetScalar(MaterialParameterNames.Roughness, 0.36f);
        _floorMat = content.RegisterMaterial(floorMat);

        var pillarMat = new AibouMaterial { Name = "Showcase_BrushedSteel", ShadingModel = MaterialShadingModel.PbrMetallicRoughness };
        pillarMat.SetVector(MaterialParameterNames.BaseColor, new Vector4(0.58f, 0.62f, 0.70f, 1f));
        pillarMat.SetScalar(MaterialParameterNames.Metallic, 0.80f);
        pillarMat.SetScalar(MaterialParameterNames.Roughness, 0.25f);
        _pillarMat = content.RegisterMaterial(pillarMat);

        var centerMat = new AibouMaterial { Name = "Showcase_ChromeMirror", ShadingModel = MaterialShadingModel.PbrMetallicRoughness };
        centerMat.SetVector(MaterialParameterNames.BaseColor, new Vector4(0.92f, 0.94f, 0.98f, 1f));
        centerMat.SetScalar(MaterialParameterNames.Metallic, 0.95f);
        centerMat.SetScalar(MaterialParameterNames.Roughness, 0.10f);
        _centerMat = content.RegisterMaterial(centerMat);

        const int paletteSize = 16;
        _orbMats = new AssetHandle<AibouMaterial>[paletteSize];
        for (int i = 0; i < paletteSize; i++)
        {
            Vector3 col = ShowcaseMeshFactory.HsvToRgb((float)i / paletteSize, 0.88f, 1.0f);
            var orbMat = new AibouMaterial { Name = $"Showcase_Orb_{i}", ShadingModel = MaterialShadingModel.Unlit };
            orbMat.SetVector(MaterialParameterNames.BaseColor, new Vector4(col * 3.5f, 1f));
            orbMat.SetVector(MaterialParameterNames.Emissive, new Vector4(col * 3.5f, 1f));
            _orbMats[i] = content.RegisterMaterial(orbMat);
        }
    }
}
