using System.Numerics;
using Aibou.Animation.Curves;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering;
using Aibou.VFX;

namespace Aibou.Samples.Shared.Showcase;

/// <summary>
/// Live interactive VFX showcase driven by <see cref="VFXSystem"/>, <see cref="ParticleEmitter"/>, and <see cref="RibbonTrail"/>:
/// floor-bouncing ember fountain, curve-driven size/color evolution, orbiting comet ribbons, and interactive firework bursts.
/// Runs identically on Windows D3D12 (<c>ReferenceApp</c>) and Browser WebGPU (<c>WebDemo</c>).
/// </summary>
public sealed class VFXShowcaseScene : IShowcaseScene
{
    private const int MaxFountainParticles = 384;
    private const int MaxBurstParticles = 192;
    private const int RibbonTrailCapacity = 24;
    private const int OrbitCometCount = 3;

    private readonly VFXSystem _vfx = new();
    private ParticleEmitter? _fountain;
    private ParticleEmitter? _firework;
    private readonly RibbonTrail[] _comets = new RibbonTrail[OrbitCometCount];

    private readonly List<uint> _staticInstances = [];
    private readonly uint[] _fountainInstanceIds = new uint[MaxFountainParticles];
    private readonly uint[] _burstInstanceIds = new uint[MaxBurstParticles];
    private readonly uint[] _cometNodeInstanceIds = new uint[OrbitCometCount * RibbonTrailCapacity];
    private readonly RibbonVertex[] _ribbonVerts = new RibbonVertex[RibbonTrailCapacity * 2];
    private readonly uint[] _ribbonIndices = new uint[RibbonTrailCapacity * 6];

    private bool _assetsInitialized;
    private AssetHandle<AibouMesh> _floorMesh;
    private AssetHandle<AibouMesh> _sparkMesh;
    private AssetHandle<AibouMesh> _orbMesh;
    private AssetHandle<AibouMaterial> _floorMat;
    private AssetHandle<AibouMaterial> _emberMat;
    private AssetHandle<AibouMaterial> _burstMat;
    private AssetHandle<AibouMaterial> _cometMat;

    private float _simTime;
    private int _activeVisualCount;

    public string Id => "vfx-particles";
    public string DisplayName => "VFX Particles & Ribbons";
    public int ActiveEntityCount => _activeVisualCount + _staticInstances.Count;

    public void Enter(ShowcaseContext ctx)
    {
        EnsureAssets(ctx.Content);
        _simTime = 0f;

        var scene = ctx.Renderer.Scene;
        scene.Tonemap = TonemapMode.Aces;
        scene.Exposure = 1.10f;
        scene.BloomThreshold = 0.85f;
        scene.BloomIntensity = 0.42f;
        scene.Sky.Turbidity = 3.0f;
        scene.Sky.IblIntensity = 0.45f;

        scene.SunLight.Direction = Vector3.Normalize(new Vector3(-0.35f, -0.8f, -0.45f));
        scene.SunLight.Color = new Vector3(0.75f, 0.82f, 1.0f);
        scene.SunLight.Intensity = 0.9f;
        scene.SunLight.CastsShadows = false;

        scene.PointLights[0] = new PointLight
        {
            Position = new Vector3(0f, 1.5f, 0f),
            Range = 16f,
            Color = new Vector3(1.0f, 0.55f, 0.18f),
            Intensity = 6.0f
        };
        scene.PointLights[1] = new PointLight
        {
            Position = new Vector3(0f, 4.5f, 0f),
            Range = 18f,
            Color = new Vector3(0.25f, 0.72f, 1.0f),
            Intensity = 4.5f
        };
        scene.PointLightCount = 2;
        scene.SpotLightCount = 0;

        var floorWorld = Matrix4x4.CreateTranslation(0f, -0.1f, 0f);
        _staticInstances.Add(scene.AddInstance(_floorMesh, _floorMat, in floorWorld));

        // Pre-allocate pooled render instances (auto-instanced by SceneDrawDispatcher -> 3 draw calls total!).
        var hidden = Matrix4x4.CreateScale(0f);
        for (int i = 0; i < _fountainInstanceIds.Length; i++)
        {
            _fountainInstanceIds[i] = scene.AddInstance(_sparkMesh, _emberMat, in hidden);
        }

        for (int i = 0; i < _burstInstanceIds.Length; i++)
        {
            _burstInstanceIds[i] = scene.AddInstance(_orbMesh, _burstMat, in hidden);
        }

        for (int i = 0; i < _cometNodeInstanceIds.Length; i++)
        {
            _cometNodeInstanceIds[i] = scene.AddInstance(_orbMesh, _cometMat, in hidden);
        }

        _vfx.Clear();
        _fountain = CreateFountainEmitter();
        _firework = CreateFireworkEmitter();
        _vfx.AddEmitter(_fountain);
        _vfx.AddEmitter(_firework);

        var ribbonWidth = new FloatCurve();
        ribbonWidth.AddKey(0f, 0.18f);
        ribbonWidth.AddKey(1f, 0.02f);
        for (int c = 0; c < OrbitCometCount; c++)
        {
            _comets[c] = new RibbonTrail(RibbonTrailCapacity, lifetimeSeconds: 0.75f, baseWidth: 0.18f)
            {
                WidthOverLifetime = ribbonWidth
            };
            _vfx.AddRibbon(_comets[c]);
        }

        // Pre-warm 1.5s so the fountain is immediately lively on frame 1.
        for (int i = 0; i < 45; i++)
        {
            StepVFX(1f / 30f);
        }

        SyncToScene(ctx);
        ctx.SetCameraPreset(new Vector3(0f, 2.5f, 0f), yaw: 0.45f, pitch: 0.28f, distance: 12.5f);
    }

    public void Update(ShowcaseContext ctx, float dt)
    {
        if (!ctx.Paused)
        {
            StepVFX(dt);
        }

        SyncToScene(ctx);
    }

    public void TriggerPrimaryAction(ShowcaseContext ctx)
    {
        if (_firework is null)
        {
            return;
        }

        float angle = _simTime * 1.7f;
        _firework.Position = new Vector3(MathF.Cos(angle) * 2.2f, 4.2f + MathF.Sin(angle * 1.3f) * 1.1f, MathF.Sin(angle) * 2.2f);
        _firework.Emit(96);
    }

    public void Exit(ShowcaseContext ctx)
    {
        var scene = ctx.Renderer.Scene;
        for (int i = 0; i < _staticInstances.Count; i++)
        {
            scene.RemoveInstance(_staticInstances[i]);
        }

        _staticInstances.Clear();

        for (int i = 0; i < _fountainInstanceIds.Length; i++)
        {
            scene.RemoveInstance(_fountainInstanceIds[i]);
            _fountainInstanceIds[i] = 0;
        }
        for (int i = 0; i < _burstInstanceIds.Length; i++)
        {
            scene.RemoveInstance(_burstInstanceIds[i]);
            _burstInstanceIds[i] = 0;
        }
        for (int i = 0; i < _cometNodeInstanceIds.Length; i++)
        {
            scene.RemoveInstance(_cometNodeInstanceIds[i]);
            _cometNodeInstanceIds[i] = 0;
        }

        _vfx.Clear();
        scene.PointLightCount = 0;
        scene.SpotLightCount = 0;
    }

    private void StepVFX(float dt)
    {
        _simTime += dt;
        _vfx.Step(dt);

        for (int c = 0; c < OrbitCometCount; c++)
        {
            float a = _simTime * (1.8f + c * 0.35f) + c * (MathF.Tau / OrbitCometCount);
            float r = 3.8f + c * 0.85f;
            float y = 2.0f + MathF.Sin(_simTime * 2.2f + c * 2.1f) * 1.25f;
            _comets[c].PushPoint(new Vector3(MathF.Cos(a) * r, y, MathF.Sin(a) * r));
        }
    }

    private void SyncToScene(ShowcaseContext ctx)
    {
        var scene = ctx.Renderer.Scene;
        var hidden = Matrix4x4.CreateScale(0f);
        int activeTotal = 0;

        if (_fountain is not null)
        {
            ReadOnlySpan<VFXParticle> particles = _fountain.ActiveParticles;
            int count = Math.Min(particles.Length, _fountainInstanceIds.Length);
            activeTotal += count;
            for (int i = 0; i < count; i++)
            {
                ref readonly VFXParticle p = ref particles[i];
                var m = Matrix4x4.CreateScale(p.Size) * Matrix4x4.CreateTranslation(p.Position);
                scene.UpdateTransform(_fountainInstanceIds[i], in m);
            }
            for (int i = count; i < _fountainInstanceIds.Length; i++)
            {
                scene.UpdateTransform(_fountainInstanceIds[i], in hidden);
            }
        }

        if (_firework is not null)
        {
            ReadOnlySpan<VFXParticle> particles = _firework.ActiveParticles;
            int count = Math.Min(particles.Length, _burstInstanceIds.Length);
            activeTotal += count;
            for (int i = 0; i < count; i++)
            {
                ref readonly VFXParticle p = ref particles[i];
                var m = Matrix4x4.CreateScale(p.Size) * Matrix4x4.CreateTranslation(p.Position);
                scene.UpdateTransform(_burstInstanceIds[i], in m);
            }
            for (int i = count; i < _burstInstanceIds.Length; i++)
            {
                scene.UpdateTransform(_burstInstanceIds[i], in hidden);
            }
        }

        Vector3 camPos = scene.Camera.Position;
        int cursor = 0;
        for (int c = 0; c < OrbitCometCount; c++)
        {
            _comets[c].BuildMesh(camPos, _ribbonVerts, _ribbonIndices, out int vCount, out _);
            int segs = Math.Min(vCount / 2, RibbonTrailCapacity);
            activeTotal += segs;
            for (int s = 0; s < RibbonTrailCapacity; s++, cursor++)
            {
                if (s < segs)
                {
                    Vector3 p0 = _ribbonVerts[s * 2].Position;
                    Vector3 p1 = _ribbonVerts[s * 2 + 1].Position;
                    Vector3 mid = (p0 + p1) * 0.5f;
                    float width = MathF.Max(0.03f, Vector3.Distance(p0, p1) * 0.5f);
                    var m = Matrix4x4.CreateScale(width) * Matrix4x4.CreateTranslation(mid);
                    scene.UpdateTransform(_cometNodeInstanceIds[cursor], in m);
                }
                else
                {
                    scene.UpdateTransform(_cometNodeInstanceIds[cursor], in hidden);
                }
            }
        }

        _activeVisualCount = activeTotal;
    }

    private static ParticleEmitter CreateFountainEmitter()
    {
        var sizeCurve = new FloatCurve();
        sizeCurve.AddKey(0f, 0.14f);
        sizeCurve.AddKey(0.65f, 0.11f);
        sizeCurve.AddKey(1f, 0.02f);

        return new ParticleEmitter(new VFXEmitterDescriptor
        {
            Name = "EmberFountain",
            MaxParticles = MaxFountainParticles,
            EmissionRate = 120f,
            Shape = VFXEmitterShape.Cone,
            ConeAngleRadians = 0.42f,
            MinSpeed = 6.5f,
            MaxSpeed = 10.5f,
            MinLifetime = 1.6f,
            MaxLifetime = 2.6f,
            MinSize = 0.12f,
            MaxSize = 0.20f,
            Gravity = new Vector3(0f, -9.81f, 0f),
            Drag = 0.25f,
            TurbulenceStrength = 1.4f,
            SizeOverLifetime = sizeCurve,
        }, seed: 1337u)
        {
            Position = new Vector3(0f, 0.15f, 0f),
            EnableFloorCollision = true,
            FloorY = 0.05f,
            BounceRestitution = 0.62f,
        };
    }

    private static ParticleEmitter CreateFireworkEmitter()
    {
        var sizeCurve = new FloatCurve();
        sizeCurve.AddKey(0f, 0.20f);
        sizeCurve.AddKey(1f, 0.02f);

        return new ParticleEmitter(new VFXEmitterDescriptor
        {
            Name = "FireworkBurst",
            MaxParticles = MaxBurstParticles,
            EmissionRate = 0f,
            Shape = VFXEmitterShape.Sphere,
            ShapeExtents = new Vector3(0.25f),
            MinSpeed = 3.5f,
            MaxSpeed = 8.5f,
            MinLifetime = 1.1f,
            MaxLifetime = 1.8f,
            Gravity = new Vector3(0f, -4.5f, 0f),
            Drag = 0.9f,
            SizeOverLifetime = sizeCurve,
            Bursts = [new VFXBurst(0.25f, 64, Cycles: 0, Interval: 2.8f)],
        }, seed: 7777u)
        {
            Position = new Vector3(0f, 4.5f, 0f),
            EnableFloorCollision = true,
            FloorY = 0.05f,
            BounceRestitution = 0.45f,
        };
    }

    private void EnsureAssets(ContentManager content)
    {
        if (_assetsInitialized)
        {
            return;
        }

        _assetsInitialized = true;

        _floorMesh = content.RegisterMesh(ShowcaseMeshFactory.CreateBoxMesh("VFXFloor", 22f, 0.2f, 22f));
        _sparkMesh = content.RegisterMesh(ShowcaseMeshFactory.CreateBoxMesh("VFXSpark", 1f, 1f, 1f));
        _orbMesh = content.RegisterMesh(ShowcaseMeshFactory.CreateSphereMesh("VFXOrb", 0.5f, rings: 8, slices: 12));

        _floorMat = content.RegisterMaterial(new AibouMaterial
        {
            Name = "VFXDarkFloor",
            ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
            Vectors = { [MaterialParameterNames.BaseColor] = new Vector4(0.10f, 0.12f, 0.16f, 1f) },
            Scalars = { [MaterialParameterNames.Metallic] = 0.35f, [MaterialParameterNames.Roughness] = 0.32f }
        });

        _emberMat = content.RegisterMaterial(new AibouMaterial
        {
            Name = "VFXEmber",
            ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = new Vector4(1.0f, 0.65f, 0.20f, 1f),
                [MaterialParameterNames.Emissive] = new Vector4(3.2f, 1.4f, 0.25f, 1f)
            },
            Scalars = { [MaterialParameterNames.Metallic] = 0.0f, [MaterialParameterNames.Roughness] = 0.4f }
        });

        _burstMat = content.RegisterMaterial(new AibouMaterial
        {
            Name = "VFXBurst",
            ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.35f, 0.85f, 1.0f, 1f),
                [MaterialParameterNames.Emissive] = new Vector4(0.75f, 2.6f, 3.8f, 1f)
            },
            Scalars = { [MaterialParameterNames.Metallic] = 0.0f, [MaterialParameterNames.Roughness] = 0.3f }
        });

        _cometMat = content.RegisterMaterial(new AibouMaterial
        {
            Name = "VFXCometRibbon",
            ShadingModel = MaterialShadingModel.PbrMetallicRoughness,
            Vectors =
            {
                [MaterialParameterNames.BaseColor] = new Vector4(0.95f, 0.35f, 0.90f, 1f),
                [MaterialParameterNames.Emissive] = new Vector4(2.8f, 0.7f, 2.6f, 1f)
            },
            Scalars = { [MaterialParameterNames.Metallic] = 0.0f, [MaterialParameterNames.Roughness] = 0.3f }
        });
    }
}
