using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Physics;
using Aibou.Rendering;

namespace Aibou.Samples.Shared.Showcase;

/// <summary>
/// Real <see cref="IPhysicsWorld3D"/> (Jolt 3D) rigid-body tower of lit PBR crates with directional shadows
/// and interactive heavy PBR cannonball firing.
/// </summary>
public sealed class PhysicsTowerShowcaseScene : IShowcaseScene
{
    private const int MaxBodies = 384;
    private readonly List<(PhysicsBodyHandle Body, uint RenderId, Vector3 Scale)> _bodies = [];

    private bool _assetsInitialized;
    private AssetHandle<AibouMesh> _crateMesh;
    private AssetHandle<AibouMesh> _ballMesh;
    private AssetHandle<AibouMaterial> _floorMat;
    private AssetHandle<AibouMaterial> _ballMat;
    private AssetHandle<AibouMaterial>[] _crateMats = [];

    private float _accumulator;
    private int _shotIndex;

    public string Id => "physics-tower";
    public string DisplayName => "Jolt 3D Tower";
    public int ActiveEntityCount => _bodies.Count;

    public void Enter(ShowcaseContext ctx)
    {
        EnsureAssets(ctx.Content);
        _accumulator = 0f;
        _shotIndex = 0;

        var scene = ctx.Renderer.Scene;
        scene.Tonemap = TonemapMode.Aces;
        scene.Exposure = 1.15f;
        scene.BloomThreshold = 1.0f;
        scene.BloomIntensity = 0.22f;
        scene.Sky.Turbidity = 2.4f;
        scene.Sky.IblIntensity = 1.1f;

        scene.SunLight.Direction = Vector3.Normalize(new Vector3(-0.55f, -0.78f, -0.42f));
        scene.SunLight.Color = new Vector3(1.0f, 0.96f, 0.88f);
        scene.SunLight.Intensity = 3.0f;
        scene.SunLight.CastsShadows = true;
        scene.PointLightCount = 0;
        scene.SpotLightCount = 0;

        BuildTower(ctx);
        ctx.SetCameraPreset(new Vector3(0f, 4.5f, 0f), yaw: 0.52f, pitch: 0.30f, distance: 21.0f);
    }

    public void Update(ShowcaseContext ctx, float dt)
    {
        var physics = ctx.Physics;
        if (physics is null)
        {
            return;
        }

        if (!ctx.Paused)
        {
            const float fixedStep = 1f / 60f;
            _accumulator = MathF.Min(_accumulator + dt, fixedStep * 4f);
            while (_accumulator >= fixedStep)
            {
                physics.Step(fixedStep);
                _accumulator -= fixedStep;
            }
        }

        var scene = ctx.Renderer.Scene;
        for (int i = 0; i < _bodies.Count; i++)
        {
            var (body, renderId, scale) = _bodies[i];
            Vector3 p = physics.GetPosition(body);
            Quaternion r = physics.GetRotation(body);
            Matrix4x4 world = Matrix4x4.CreateScale(scale) *
                              Matrix4x4.CreateFromQuaternion(r) *
                              Matrix4x4.CreateTranslation(p);
            scene.UpdateTransform(renderId, in world);
        }
    }

    public void TriggerPrimaryAction(ShowcaseContext ctx)
    {
        var physics = ctx.Physics;
        if (physics is null || _bodies.Count >= MaxBodies)
        {
            return;
        }

        float angle = (_shotIndex++ % 5 - 2) * 0.14f;
        var startPos = new Vector3(MathF.Sin(angle) * 16f, 5.2f, MathF.Cos(angle) * 16f);
        var aimDir = Vector3.Normalize(new Vector3(0f, 4.5f, 0f) - startPos);

        var ball = physics.CreateBody(RigidBody3DDesc.DynamicSphere(startPos, radius: 1.05f, restitution: 0.35f));
        physics.SetLinearVelocity(ball, aimDir * 34f + new Vector3(0f, 2.5f, 0f));

        var scale = new Vector3(2.1f);
        var world = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(startPos);
        uint renderId = ctx.Renderer.Scene.AddInstance(_ballMesh, _ballMat, in world);
        _bodies.Add((ball, renderId, scale));
    }

    public void Exit(ShowcaseContext ctx)
    {
        var physics = ctx.Physics;
        var scene = ctx.Renderer.Scene;
        for (int i = 0; i < _bodies.Count; i++)
        {
            if (physics is not null)
            {
                physics.DestroyBody(_bodies[i].Body);
            }

            scene.RemoveInstance(_bodies[i].RenderId);
        }
        _bodies.Clear();
    }

    private void BuildTower(ShowcaseContext ctx)
    {
        var physics = ctx.Physics;
        var scene = ctx.Renderer.Scene;
        if (physics is null)
        {
            return;
        }

        var floorBody = physics.CreateBody(RigidBody3DDesc.StaticBox(new Vector3(0f, -0.5f, 0f), new Vector3(18f, 0.5f, 18f)));
        var floorScale = new Vector3(36f, 1f, 36f);
        var floorWorld = Matrix4x4.CreateScale(floorScale) * Matrix4x4.CreateTranslation(0f, -0.5f, 0f);
        uint floorRenderId = scene.AddInstance(_crateMesh, _floorMat, in floorWorld);
        _bodies.Add((floorBody, floorRenderId, floorScale));

        for (int y = 0; y < 10; y++)
        {
            for (int z = 0; z < 4; z++)
            {
                for (int x = 0; x < 4; x++)
                {
                    var pos = new Vector3((x - 1.5f) * 1.08f, 0.52f + y * 1.02f, (z - 1.5f) * 1.08f);
                    var crate = physics.CreateBody(RigidBody3DDesc.DynamicBox(pos, new Vector3(0.5f, 0.5f, 0.5f), restitution: 0.12f, friction: 0.65f));
                    var world = Matrix4x4.CreateTranslation(pos);
                    uint renderId = scene.AddInstance(_crateMesh, _crateMats[y % _crateMats.Length], in world);
                    _bodies.Add((crate, renderId, Vector3.One));
                }
            }
        }
    }

    private void EnsureAssets(ContentManager content)
    {
        if (_assetsInitialized)
        {
            return;
        }

        _assetsInitialized = true;

        _crateMesh = content.RegisterMesh(ShowcaseMeshFactory.CreateBoxMesh("Showcase_PhysicsCrate", 1f, 1f, 1f));
        _ballMesh = content.RegisterMesh(ShowcaseMeshFactory.CreateSphereMesh("Showcase_Cannonball", 0.5f, rings: 16, slices: 24));

        var floorMat = new AibouMaterial { Name = "Showcase_ArenaFloor", ShadingModel = MaterialShadingModel.PbrMetallicRoughness };
        floorMat.SetVector(MaterialParameterNames.BaseColor, new Vector4(0.20f, 0.24f, 0.30f, 1f));
        floorMat.SetScalar(MaterialParameterNames.Metallic, 0.18f);
        floorMat.SetScalar(MaterialParameterNames.Roughness, 0.55f);
        _floorMat = content.RegisterMaterial(floorMat);

        var ballMat = new AibouMaterial { Name = "Showcase_MoltenBall", ShadingModel = MaterialShadingModel.PbrMetallicRoughness };
        ballMat.SetVector(MaterialParameterNames.BaseColor, new Vector4(0.95f, 0.36f, 0.15f, 1f));
        ballMat.SetVector(MaterialParameterNames.Emissive, new Vector4(1.6f, 0.45f, 0.10f, 1f));
        ballMat.SetScalar(MaterialParameterNames.Metallic, 0.85f);
        ballMat.SetScalar(MaterialParameterNames.Roughness, 0.22f);
        _ballMat = content.RegisterMaterial(ballMat);

        _crateMats = new AssetHandle<AibouMaterial>[10];
        for (int i = 0; i < _crateMats.Length; i++)
        {
            float t = i / 9f;
            var mat = new AibouMaterial { Name = $"Showcase_CrateLayer_{i}", ShadingModel = MaterialShadingModel.PbrMetallicRoughness };
            mat.SetVector(MaterialParameterNames.BaseColor, new Vector4(0.25f + 0.65f * t, 0.62f - 0.22f * t, 0.82f - 0.42f * t, 1f));
            mat.SetScalar(MaterialParameterNames.Metallic, 0.22f);
            mat.SetScalar(MaterialParameterNames.Roughness, 0.42f);
            _crateMats[i] = content.RegisterMaterial(mat);
        }
    }
}
