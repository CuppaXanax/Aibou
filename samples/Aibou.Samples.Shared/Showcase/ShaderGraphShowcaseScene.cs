using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering;
using Aibou.Rendering.Materials;
using Aibou.Rendering.Shaders;
using Aibou.RHI.Shaders.Graph;

namespace Aibou.Samples.Shared.Showcase;

/// <summary>
/// C# <see cref="ShaderGraphBuilder"/> showcase compiling <c>Custom/NebulaOrb</c> and <c>Custom/Pedestal</c>
/// to both HLSL (D3D12) and WGSL (WebGPU), with Preetham sky + IBL and interactive Nebula/Soap/Portal/Geode presets.
/// </summary>
public sealed class ShaderGraphShowcaseScene : IShowcaseScene
{
    private const string OrbTemplateName = "Custom/NebulaOrb";
    private const string PedestalTemplateName = "Custom/Pedestal";
    private static readonly string[] PresetNames = ["Nebula Orb", "Soap Bubble", "Portal Vortex", "Molten Geode"];

    private readonly List<uint> _staticInstances = [];
    private readonly uint[] _moonIds = new uint[4];
    private bool _assetsInitialized;

    private AssetHandle<AibouMesh> _sphereMesh;
    private AssetHandle<AibouMesh> _moonMesh;
    private AssetHandle<AibouMesh> _floorMesh;
    private AssetHandle<AibouMaterial> _orbMatHandle;
    private AssetHandle<AibouMaterial> _pedMatHandle;
    private AssetHandle<AibouMaterial> _goldMoonMat;
    private AssetHandle<AibouMaterial> _chromeMoonMat;
    private AibouMaterial? _orbAibouMat;
    private AibouMaterial? _pedAibouMat;

    private MaterialInstance? _orbInstance;
    private MaterialInstance? _pedInstance;
    private MaterialParamId _orbTimeParam;
    private MaterialParamId _orbPresetParam;
    private MaterialParamId _pedTimeParam;

    private float _simTime;
    private int _preset;

    public string Id => "shader-graph";
    public string DisplayName => $"ShaderGraph ({PresetNames[_preset]})";
    public int ActiveEntityCount => _staticInstances.Count + _moonIds.Length;

    public void Enter(ShowcaseContext ctx)
    {
        EnsureAssets(ctx);
        _simTime = 0f;

        var scene = ctx.Renderer.Scene;
        scene.Tonemap = TonemapMode.Aces;
        scene.Exposure = 1.15f;
        scene.BloomThreshold = 0.90f;
        scene.BloomIntensity = 0.32f;

        scene.Sky.Turbidity = 2.6f;
        scene.Sky.IblIntensity = 1.35f;
        scene.SunLight.Direction = Vector3.Normalize(new Vector3(-0.6f, -0.35f, -0.7f));
        scene.SunLight.Color = new Vector3(1.0f, 0.90f, 0.78f);
        scene.SunLight.Intensity = 3.2f;
        scene.SunLight.CastsShadows = true;

        scene.PointLights[0] = new PointLight
        {
            Position = new Vector3(0f, 1.95f, 0f),
            Range = 10f,
            Color = new Vector3(0.45f, 0.75f, 1.0f),
            Intensity = 3.5f
        };
        scene.PointLightCount = 1;
        scene.SpotLightCount = 0;

        var floorWorld = Matrix4x4.Identity;
        _staticInstances.Add(scene.AddInstance(_floorMesh, _pedMatHandle, in floorWorld));

        var orbWorld = Matrix4x4.CreateTranslation(0f, 1.95f, 0f);
        _staticInstances.Add(scene.AddInstance(_sphereMesh, _orbMatHandle, in orbWorld));

        for (int m = 0; m < _moonIds.Length; m++)
        {
            var ident = Matrix4x4.Identity;
            _moonIds[m] = scene.AddInstance(_moonMesh, (m & 1) == 0 ? _goldMoonMat : _chromeMoonMat, in ident);
        }

        ctx.SetCameraPreset(new Vector3(0f, 1.65f, 0f), yaw: 0.45f, pitch: 0.24f, distance: 5.6f);
        UpdateOrbAndMoons(ctx);
    }

    public void Update(ShowcaseContext ctx, float dt)
    {
        if (!ctx.Paused)
        {
            _simTime += dt;
        }

        UpdateOrbAndMoons(ctx);
    }

    public void TriggerPrimaryAction(ShowcaseContext ctx)
    {
        _preset = (_preset + 1) % PresetNames.Length;
    }

    public void Exit(ShowcaseContext ctx)
    {
        var scene = ctx.Renderer.Scene;
        for (int i = 0; i < _staticInstances.Count; i++)
        {
            scene.RemoveInstance(_staticInstances[i]);
        }

        _staticInstances.Clear();

        for (int i = 0; i < _moonIds.Length; i++)
        {
            scene.RemoveInstance(_moonIds[i]);
            _moonIds[i] = 0;
        }

        scene.PointLightCount = 0;
        scene.SpotLightCount = 0;
    }

    private void UpdateOrbAndMoons(ShowcaseContext ctx)
    {
        _orbInstance?.SetScalar(_orbTimeParam, _simTime);
        _orbInstance?.SetScalar(_orbPresetParam, _preset);
        _pedInstance?.SetScalar(_pedTimeParam, _simTime);

        var scene = ctx.Renderer.Scene;
        scene.PointLights[0].Color = _preset switch
        {
            1 => new Vector3(0.85f, 0.92f, 1.0f),
            2 => new Vector3(0.95f, 0.55f, 0.25f),
            3 => new Vector3(1.0f, 0.35f, 0.08f),
            _ => new Vector3(0.45f, 0.72f, 1.0f)
        };
        Vector3 orbCenter = new(0f, 1.95f, 0f);
        for (int m = 0; m < _moonIds.Length; m++)
        {
            float angle = _simTime * (0.65f + m * 0.18f) + m * (MathF.PI * 0.5f);
            float radius = 2.45f + (m & 1) * 0.55f;
            float y = orbCenter.Y + MathF.Sin(_simTime * 1.4f + m * 1.7f) * 0.55f;
            var world = Matrix4x4.CreateRotationY(_simTime * 1.2f) *
                        Matrix4x4.CreateTranslation(MathF.Cos(angle) * radius, y, MathF.Sin(angle) * radius);
            scene.UpdateTransform(_moonIds[m], in world);
        }
    }

    private void EnsureAssets(ShowcaseContext ctx)
    {
        if (_assetsInitialized)
        {
            return;
        }

        var renderer = ctx.Renderer;
        var content = ctx.Content;

        if (renderer.ShaderLibrary is not null && renderer.Materials is not null)
        {
            ShaderAsset orbShader = renderer.ShaderLibrary.RegisterShaderGraph(BuildOrbGraph(), ShadingModelId.Pbr);
            renderer.Materials.RegisterTemplate(new MaterialTemplate(OrbTemplateName, orbShader, ShadingModelId.Pbr));

            ShaderAsset pedShader = renderer.ShaderLibrary.RegisterShaderGraph(BuildPedestalGraph(), ShadingModelId.Pbr);
            renderer.Materials.RegisterTemplate(new MaterialTemplate(PedestalTemplateName, pedShader, ShadingModelId.Pbr));
        }

        _sphereMesh = content.RegisterMesh(ShowcaseMeshFactory.CreateSphereMesh("Showcase_NebulaOrb", 1.45f, rings: 36, slices: 54));
        _moonMesh = content.RegisterMesh(ShowcaseMeshFactory.CreateSphereMesh("Showcase_OrbitMoon", 0.24f, rings: 16, slices: 24));
        _floorMesh = content.RegisterMesh(ShowcaseMeshFactory.CreateFloorQuad("Showcase_PedestalFloor", 20f));

        _orbAibouMat = new AibouMaterial
        {
            Name = "Showcase_NebulaOrbMat",
            ShaderTemplate = renderer.ShaderLibrary is not null ? OrbTemplateName : null,
            ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
            Vectors = { [MaterialParameterNames.BaseColor] = Vector4.One, [MaterialParameterNames.Emissive] = new Vector4(Vector3.One, 1f) },
            Scalars = { [MaterialParameterNames.Metallic] = 0.8f, [MaterialParameterNames.Roughness] = 0.08f }
        };
        _orbMatHandle = content.RegisterMaterial(_orbAibouMat);

        _pedAibouMat = new AibouMaterial
        {
            Name = "Showcase_PedestalMat",
            ShaderTemplate = renderer.ShaderLibrary is not null ? PedestalTemplateName : null,
            ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
            Vectors = { [MaterialParameterNames.BaseColor] = Vector4.One, [MaterialParameterNames.Emissive] = new Vector4(Vector3.One, 1f) },
            Scalars = { [MaterialParameterNames.Metallic] = 0.65f, [MaterialParameterNames.Roughness] = 0.20f }
        };
        _pedMatHandle = content.RegisterMaterial(_pedAibouMat);

        _goldMoonMat = content.RegisterMaterial(new AibouMaterial
        {
            Name = "Showcase_GoldMoon",
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.95f, 0.78f, 0.35f, 1f) },
            Scalars = { [MaterialParameterNames.Metallic] = 0.95f, [MaterialParameterNames.Roughness] = 0.14f }
        });

        _chromeMoonMat = content.RegisterMaterial(new AibouMaterial
        {
            Name = "Showcase_ChromeMoon",
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.85f, 0.92f, 1.0f, 1f) },
            Scalars = { [MaterialParameterNames.Metallic] = 0.98f, [MaterialParameterNames.Roughness] = 0.08f }
        });

        if (renderer.Materials is not null)
        {
            _orbInstance = renderer.Materials.Resolve(_orbMatHandle, _orbAibouMat);
            _orbInstance.Template.TryGetParameterId("SimTime", out _orbTimeParam);
            _orbInstance.Template.TryGetParameterId("Preset", out _orbPresetParam);

            _pedInstance = renderer.Materials.Resolve(_pedMatHandle, _pedAibouMat);
            _pedInstance.Template.TryGetParameterId("SimTime", out _pedTimeParam);
        }

        _assetsInitialized = true;
    }

    public static ShaderGraph BuildOrbGraph()
    {
        var g = new ShaderGraphBuilder(OrbTemplateName);
        Expr<float> time = g.Param("SimTime", 0f);
        Expr<float> preset = g.Param("Preset", 0f);
        Expr<Vector2> position = g.WorldPos().Xz;
        Expr<float> radius = g.Length(position);
        Expr<float> pulse = 0.5f + 0.5f * g.Sin(time * 1.7f + radius * 5f);
        Expr<float> ring = g.Pow(2.7182817f, g.Abs(radius - 1.1f) * -8f);
        Expr<Vector3> nebula = g.Lerp<Vector3>(new Vector3(0.18f, 0.04f, 0.62f), new Vector3(0.02f, 0.72f, 1.1f), pulse);
        Expr<Vector3> soap = g.Lerp<Vector3>(new Vector3(0.72f, 0.82f, 1.05f), new Vector3(0.12f, 0.78f, 0.82f), pulse);
        Expr<Vector3> portal = g.Lerp<Vector3>(new Vector3(0.04f, 0.72f, 1.25f), new Vector3(1.3f, 0.3f, 0.04f), pulse);
        Expr<Vector3> geode = g.Lerp<Vector3>(new Vector3(0.18f, 0.025f, 0.01f), new Vector3(1.5f, 0.52f, 0.05f), pulse);
        Expr<Vector3> color = g.Lerp(nebula, soap, g.Saturate(preset));
        color = g.Lerp(color, portal, g.Saturate(preset - 1f));
        color = g.Lerp(color, geode, g.Saturate(preset - 2f));
        Expr<Vector3> emissive = color * (0.25f + ring * 1.2f);
        g.Surface(albedo: color, metallic: 0.78f, roughness: 0.12f, emissive: emissive);
        return g.Build();
    }

    public static ShaderGraph BuildPedestalGraph()
    {
        var g = new ShaderGraphBuilder(PedestalTemplateName);
        Expr<float> t = g.Param("SimTime", 0f);
        Expr<Vector2> p = g.WorldPos().Xz;
        Expr<float> r = g.Length(p);

        Expr<Vector2> grid = g.Abs(g.Frac(p * 0.5f - 0.5f) - 0.5f) / g.Param("LineWidth", 0.04f);
        Expr<float> lineMask = 1f - g.Saturate(g.Min(grid.X, grid.Y));
        Expr<float> pulse = 0.75f + 0.25f * g.Sin(t * 2.5f);
        Expr<float> ring = g.Pow(2.7182817f, g.Abs(r - 2.15f) * -8f) * pulse;
        Expr<float> ring2 = g.Pow(2.7182817f, g.Abs(r - 3.6f) * -10f) * 0.35f;

        Expr<Vector3> albedo = g.Lerp(g.Param("TileColor", new Vector3(0.06f, 0.07f, 0.095f)), new Vector3(0.14f, 0.17f, 0.22f), lineMask * 0.35f);
        Expr<Vector3> emissive = g.Param("InnerRingColor", new Vector3(0.12f, 0.65f, 1.25f)) * ring
            + g.Param("OuterRingColor", new Vector3(0.75f, 0.22f, 0.95f)) * ring2;

        g.Surface(albedo: albedo, metallic: 0.65f, roughness: g.Lerp<float>(0.18f, 0.42f, lineMask), emissive: emissive);
        return g.Build();
    }
}
