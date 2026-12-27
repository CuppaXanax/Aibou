using System.Numerics;
using Aibou.Core.Deformation;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering;
using Aibou.VFX;
using Material = Aibou.Content.AssetHandle<Aibou.Content.Assets.AibouMaterial>;

namespace Aibou.Benchmarks.Core;

public sealed partial class StressScene : IDisposable
{
    public static readonly string[] SceneNames = ["skyline", "battle", "garden", "street", "candles", "knights", "castle"];

    private readonly RenderScene _scene;
    private readonly ContentManager _content;
    private readonly IAnimationSystem _animation;
    private readonly Random _random = new(123);
    private readonly Dictionary<Material, SceneGeometry> _static = [];
    private readonly List<Action<float, float>> _updates = [];
    private readonly List<uint> _instances = [];
    private readonly HashSet<Material> _materials = [];
    private readonly List<(uint Instance, DeformationHandle Rig)> _characters = [];
    private float _time;
    public int CharacterCount => _characters.Count;
    public int ObjectCount => _instances.Count;
    public int MaterialCount => _materials.Count;
    public int VrmModelCount { get; private set; }
    public int Triangles { get; private set; }

    /// <summary>
    /// Pre-reserves statically provisioned GPU instance and draw capacities on <paramref name="options"/>
    /// (at least 32,768 instances and 65,536 draws/frame) so hosting large stress scenes like Skyline or Battle
    /// never overflows or drops draws at runtime.
    /// </summary>
    public static void ReserveStressCapacity(RendererOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.MaxSceneInstances = Math.Max(options.MaxSceneInstances, 32768);
        options.MaxDrawsPerFrame = Math.Max(options.MaxDrawsPerFrame, 65536);
    }

    public static void ConfigureRenderer(RendererOptions options, string name, uint width, uint height)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Width = width;
        options.Height = height;
        options.EnableTemporalJitter = false;
        options.EnableClusteredLighting = true;
        options.EnableDepthPrePass = name is "battle" or "skyline";
        options.EnableSky = name is not ("candles" or "knights");
        options.EnableProbeGi = false;
        options.EnableSsr = name is "street" or "garden" or "castle";
        options.SsrIntensity = 1;
        options.EnableMotionBlur = name == "skyline";
        if (name is "skyline" or "battle")
        {
            ReserveStressCapacity(options);
            options.EnableSsao = true;
            options.SmallFeatureMinScreenRadiusPx = name == "battle" ? 3.5f : 2.0f;
        }
        if (name == "battle")
        {
            options.OutlineMaxDistance = 22f;
            options.HairShadowMaxDistance = 22f;
            options.TransparentMinScreenRadiusPx = 6f;
        }
        options.ShadowDistance = name switch { "skyline" => 200, "battle" or "castle" => 125, _ => 60 };
        options.UsePostProcessing(bloom: true, fxaa: true);
    }

    public StressScene(string name, RenderScene scene, ContentManager content, IAnimationSystem animation)
    {
        _scene = scene;
        _content = content;
        _animation = animation;
        scene.Camera.FarPlane = 500;
        scene.BloomIntensity = .36f;
        switch (name)
        {
            case "skyline":
                Skyline();
                break;
            case "battle":
                Battle();
                break;
            case "garden":
                Garden();
                break;
            case "street":
                Street();
                break;
            case "candles":
                Candles();
                break;
            case "knights":
                Knights();
                break;
            case "castle":
                Castle();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(name));
        }
        foreach (var (material, geometry) in _static)
        {
            Add(Mesh(geometry), material, Matrix4x4.Identity);
        }

        _static.Clear();
    }

    public void Update(double dt)
    {
        float step = (float)Math.Min(dt, .1);
        _time += step;
        foreach (var update in _updates)
        {
            update(_time, step);
        }
    }

    private void Camera(Vector3 position, Vector3 target)
    {
        _scene.Camera.Position = position;
        _scene.Camera.Target = target;
    }

    private float Range(float lo, float hi) => lo + (hi - lo) * _random.NextSingle();

    private Material Mat(Vector3 color, float roughness = .65f, float metal = 0, float glow = 0,
        float alpha = 1, AssetHandle<AibouTexture> texture = default)
    {
        var mat = new AibouMaterial
        {
            Name = $"Scene material {color}",
            CullMode = MaterialCullMode.Back,
            BlendMode = alpha < 1 ? MaterialBlendMode.AlphaBlend : MaterialBlendMode.Opaque
        };
        mat.SetVector(MaterialParameterNames.BaseColor, new(color, alpha));
        mat.SetScalar(MaterialParameterNames.Roughness, roughness);
        mat.SetScalar(MaterialParameterNames.Metallic, metal);
        if (glow > 0)
        {
            mat.SetVector(MaterialParameterNames.Emissive, new(color * glow, 0));
        }

        if (texture.IsValid)
        {
            mat.SetTexture(MaterialParameterNames.BaseColor, texture);
        }

        return _content.RegisterMaterial(mat);
    }

    private SceneGeometry Static(Material mat)
    {
        if (!_static.TryGetValue(mat, out var geometry))
        {
            _static.Add(mat, geometry = new SceneGeometry());
        }

        return geometry;
    }

    private readonly record struct Shape(AssetHandle<AibouMesh> Handle, int Triangles);

    private Shape Mesh(SceneGeometry geometry)
    {
        var mesh = geometry.Build("Stress scene mesh");
        return new(_content.RegisterMesh(mesh), mesh.Indices.Length / 3);
    }

    public void Dispose()
    {
        foreach (var character in _characters)
        {
            _animation.DestroyInstance(character.Rig);
        }

        _characters.Clear();
        _materials.Clear();
        for (int i = 0; i < _instances.Count; i++)
        {
            _scene.RemoveInstance(_instances[i]);
        }

        _instances.Clear();
        _scene.PointLightCount = 0;
        _scene.SpotLightCount = 0;
        _updates.Clear();
    }

    private uint Add(Shape mesh, Material material, Matrix4x4 world, DeformationHandle rig = default)
    {
        Triangles += mesh.Triangles;
        _materials.Add(material);
        uint id = _scene.AddInstance(mesh.Handle, material, world, rig);
        _instances.Add(id);
        return id;
    }

    private static Matrix4x4 Pose(Vector3 position, Vector3 scale, float yaw = 0) =>
        Matrix4x4.CreateScale(scale) * Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(position);

    private int Point(Vector3 p, Vector3 color, float intensity, float range)
    {
        int index = _scene.PointLightCount++;
        _scene.PointLights[index] = new PointLight { Position = p, Color = color, Intensity = intensity, Range = range };
        return index;
    }

    private int Spot(Vector3 p, Vector3 direction, Vector3 color, float intensity, float range)
    {
        int index = _scene.SpotLightCount++;
        var spot = SpotLight.Create(p, direction, range, .89f, 1.27f, color, intensity);
        spot.CastShadows = true;
        _scene.SpotLights[index] = spot;
        return index;
    }

    // Pre-roll a full pool, then replace expired particles in-place to keep the rendered count fixed.
    private void Particles(Shape shape, Material material, Vector3 origin, Vector3 scale, VFXEmitterDescriptor settings)
    {
        var emitter = new ParticleEmitter(settings, (uint)_random.Next()) { Position = origin };
        settings.EmissionRate = settings.MaxParticles / settings.MaxLifetime;
        for (int i = 0; i < 60; i++)
        {
            emitter.Step(settings.MaxLifetime / 60);
        }

        settings.EmissionRate = 0;
        var ids = new uint[emitter.Capacity];
        for (int i = 0; i < ids.Length; i++)
        {
            ids[i] = Add(shape, material, Matrix4x4.Identity);
        }

        _updates.Add((_, dt) =>
        {
            emitter.Step(dt);
            emitter.Emit(emitter.Capacity - emitter.ActiveCount);
            var particles = emitter.ActiveParticles;
            for (int i = 0; i < particles.Length; i++)
            {
                ref readonly var p = ref particles[i];
                _scene.UpdateTransform(ids[i], Pose(p.Position, scale * p.Size));
            }
        });
    }
}
