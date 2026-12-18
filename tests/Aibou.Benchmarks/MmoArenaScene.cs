using System.Numerics;
using Aibou.Animation;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Platform;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.World;
using Aibou.World.Components;
using static Aibou.Benchmarks.MmoArenaNetwork;
using static Aibou.Benchmarks.MmoArenaLayout;

namespace Aibou.Benchmarks;

internal sealed class MmoArenaScene
{
    private readonly RenderScene _scene;
    private readonly Entity[] _players;
    private readonly Entity _camera;
    private readonly uint[] _instances;
    private readonly Vector3[] _previous;
    private readonly AssetHandle<AibouMesh> _cube, _orb;
    private readonly AssetHandle<AibouMaterial> _cyan, _gold, _mint, _rose;
    private readonly AssetHandle<AibouMaterial>[] _islandMaterials = [];
    private readonly PropInstance[] _props = [];
    private struct PropInstance
    {
        internal EntityId Entity;
        internal MmoIsland.Prop State;
        internal uint Body, Detail;
    }
    private readonly uint _marker;
    private readonly float _avatarLift;
    private float _yaw = -.38f, _pitch = .43f, _distance = 20;
    private bool _follow;

    internal MmoArenaScene(IAibouHost host, RendererSubsystem renderer, string? avatar, MmoArenaLayout layout)
    {
        _players = new Entity[layout.LocalCapacity];
        _instances = new uint[layout.ActiveEntities];
        _previous = new Vector3[layout.FirstCrystal];
        if (layout.LargeWorld)
        {
            _pitch = .79f;
            _distance = layout.IsIsland ? 37 : 35;
        }
        var world = host.Services.GetRequiredService<EntityWorld>();
        var content = host.Services.GetRequiredService<ContentManager>();
        var animation = host.Services.GetRequiredService<IAnimationSystem>();
        _avatarLift = avatar is null ? .6f : 0;
        var vrm = content.LoadModelAsync(avatar ?? "crowd://avatar.vrm").GetAwaiter().GetResult();
        if (!content.TryGetModel(vrm, out var model) || model is null ||
            !content.TryGetSkeleton(model.Skeleton, out var skeleton) || skeleton is null)
        {
            throw new InvalidOperationException("Missing arena avatar skeleton.");
        }

        AnimeCrowdBenchmarkRunner.ConfigureAnimeMaterials(content, renderer, model);
        var strides = new AssetHandle<AibouAnimationClip>[8];
        for (int i = 0; i < strides.Length; i++)
        {
            strides[i] = content.RegisterAnimationClip(Stride(skeleton, i));
        }

        for (int i = 0; i < _players.Length; i++)
        {
            var entity = _players[i] = world.Spawn();
            if (!world.BindModelAnimation(entity, vrm))
            {
                throw new InvalidOperationException("Failed to bind arena avatar animation.");
            }

            animation.PlayClip(entity.GetRef<AnimatorData>().Handle, strides[i % strides.Length]);
            entity.Set(RenderModelData.Create(vrm));
        }

        _scene = renderer.Scene;
        _scene.Tonemap = TonemapMode.Aces;
        _scene.BloomIntensity = .22f;
        _scene.BloomThreshold = 1.15f;
        _scene.VignetteStrength = .32f;
        _camera = world.Spawn();
        _camera.Set(CameraData.CreatePrimary());
        world.Spawn().Set(DirectionalLightData.CreateDefault());
        _cube = content.RegisterMesh(ClusteredLightsDemoRunner.CreateBoxMesh("Arena plate", 1, 1, 1));
        _orb = content.RegisterMesh(ClusteredLightsDemoRunner.CreateSphereMesh("Plasma", 1, 8, 12));

        AssetHandle<AibouMaterial> Material(string name, Vector3 tint, float glow = 0)
        {
            var m = new AibouMaterial { Name = name, ShadingModel = MaterialShadingModel.PbrMetallicRoughness };
            m.SetVector(MaterialParameterNames.BaseColor, new Vector4(tint, 1));
            m.SetVector(MaterialParameterNames.Emissive, new Vector4(tint * glow, 1));
            m.SetScalar(MaterialParameterNames.Metallic, .32f);
            m.SetScalar(MaterialParameterNames.Roughness, .45f);
            return content.RegisterMaterial(m);
        }

        _cyan = Material("Ion", new(.01f, .53f, 1), 6);
        _gold = Material("Solar", new(1, .28f, .015f), 7);
        _mint = Material("Charge", new(.02f, .86f, .48f), 1.45f);
        _rose = Material("Hunter", new(1, .025f, .19f), 1.8f);
        _marker = _scene.AddInstance(_orb, _gold, Matrix4x4.Identity);
        if (layout.IsIsland)
        {
            _props = new PropInstance[layout.ScopeCapacity];
            _islandMaterials =
            [
                Material("Sandstone", new(.66f, .42f, .24f)), Material("Cladding", new(.24f, .12f, .085f)),
                Material("Bark", new(.21f, .092f, .045f)), Material("Canopy", new(.06f, .39f, .135f)),
                Material("Cache", new(.35f, .15f, .03f)), Material("Cache trim", new(1, .44f, .05f), 1.2f),
                Material("Supply", new(.055f, .12f, .17f)), _mint
            ];
            var grass = Material("Island grass", new(.09f, .25f, .135f));
            var trail = Material("Sunlit trail", new(.37f, .29f, .16f));
            _scene.AddInstance(_cube, grass, Matrix4x4.CreateScale(240, 1, 240) * Matrix4x4.CreateTranslation(0, -.51f, 0));
            for (int i = 0; i < 3; i++)
            {
                _scene.AddInstance(_cube, trail, Matrix4x4.CreateScale(3 + i, .02f, 125) *
                    Matrix4x4.CreateRotationY(i * 1.19f) * Matrix4x4.CreateTranslation(i * 7 - 6, -.009f + .002f * i, 0));
            }
            return;
        }
        var plate = Material("Titanium", new(.076f, .145f, .22f));
        var basalt = Material("Basalt", new(.024f, .045f, .095f));
        var line = Material("Circuit", new(.04f, .36f, .64f), .8f);
        _scene.AddInstance(_cube, basalt, Matrix4x4.CreateScale(80, 1, 80) * Matrix4x4.CreateTranslation(0, -.54f, 0));
        for (int x = -8; x < 8; x++)
        {
            for (int z = -8; z < 8; z++)
        {
            var center = new Vector3(x * 4 + 2, -.22f, z * 4 + 2);
            if (center.Length() < 34)
                {
                    _scene.AddInstance(_cube, plate, Matrix4x4.CreateScale(3.94f, .44f, 3.94f) * Matrix4x4.CreateTranslation(center));
                }
            }
        }

        for (int i = 0; i < 96; i++)
        {
            var angle = Matrix4x4.CreateRotationY(MathF.Tau * i / 96);
            void Part(AssetHandle<AibouMaterial> material, float r, float y, float w, float h, float d) =>
                _scene.AddInstance(_cube, material, Matrix4x4.CreateScale(w, h, d) * Matrix4x4.CreateTranslation(0, y, r) * angle);

            Part(line, 7, .008f, .4f, .014f, .09f);
            Part(line, 18, .008f, 1.12f, .014f, .075f);
            Part(basalt, Radius, .65f, 2.06f, 1.5f, 1);
            Part(i % 12 < 3 ? _gold : _cyan, Radius - .52f, 1.25f, 1.92f, .075f, .06f);
            if (i % 4 != 0)
            {
                continue;
            }

            Part(plate, Radius, 2.5f, 1.05f, 5, 1.45f);
            Part(i % 12 == 0 ? _gold : _cyan, Radius - .75f, 3.4f, .28f, 3.6f, .1f);
            Part(basalt, Radius + 6, 3.5f, 5, 8 + i % 7, 6);
            Part(line, Radius + 2.95f, 6.5f, 4.5f, .18f, .1f);
        }
    }

    private static AibouAnimationClip Stride(AibouSkeleton skeleton, int phase)
    {
        float[] times = [0, .16f, .32f, .48f, .64f];
        var channels = new List<JointAnimationChannel>();
        for (int i = 0; i < skeleton.Joints.Length; i++)
        {
            var joint = skeleton.Joints[i];
            string bone = (joint.HumanoidBoneName ?? joint.Name).ToLowerInvariant();
            float side = bone.Contains("left", StringComparison.Ordinal) ? 1 : -1;
            var keys = new Quaternion[times.Length];
            for (int k = 0; k < keys.Length; k++)
            {
                float swing = side * MathF.Sin(MathF.Tau * (phase / 8f + k / 4f));
                var rotation = bone switch
                {
                    "leftupperleg" or "rightupperleg" => Quaternion.CreateFromAxisAngle(Vector3.UnitX, swing * .48f),
                    "leftlowerleg" or "rightlowerleg" => Quaternion.CreateFromAxisAngle(Vector3.UnitX, .38f - swing * .34f),
                    "leftupperarm" or "rightupperarm" => Quaternion.CreateFromYawPitchRoll(0, -.48f * swing, -side * 1.18f),
                    "spine" => Quaternion.CreateFromYawPitchRoll(.15f * swing, .14f, 0),
                    "head" => Quaternion.CreateFromAxisAngle(Vector3.UnitY, -.09f * swing),
                    _ => default
                };
                if (rotation == default)
                {
                    break;
                }

                keys[k] = joint.RestLocalTransform.Rotation * rotation;
            }
            if (keys[0] != default)
            {
                channels.Add(new JointAnimationChannel { JointIndex = i, Times = times, Rotations = keys });
            }
        }
        return new AibouAnimationClip { Name = $"Stride{phase}", DurationSeconds = times[^1], JointChannels = [.. channels] };
    }

    internal void Control(IInputState input)
    {
        if (input.WasKeyPressed(KeyCode.F))
        {
            _follow = !_follow;
        }

        if (input.IsMouseButtonDown(MouseButton.Left))
        {
            _yaw -= input.MouseDelta.X * .007f;
            _pitch = Math.Clamp(_pitch + input.MouseDelta.Y * .006f, .08f, 1.5f);
        }
        _distance = Math.Clamp(_distance - input.ScrollWheelDelta, 3, 65);
    }

    internal void Draw(View view, float time)
    {
        var own = view.Poses[0].Position;
        var target = (_follow ? own : Vector3.Zero) + Vector3.UnitY;
        if (view.Layout.LargeWorld && !_follow)
        {
            target += new Vector3(MathF.Cos(_yaw), 0, -MathF.Sin(_yaw)) * (_distance * .09f);
        }
        _camera.GetRef<CameraData>().LookAtTarget = target;
        var camera = _camera;
        camera.Position = target + Vector3.Transform(Vector3.UnitZ * _distance, Quaternion.CreateFromYawPitchRoll(_yaw, -_pitch, 0));
        _scene.UpdateTransform(_marker, Matrix4x4.CreateScale(.58f, .015f, .58f) * Matrix4x4.CreateTranslation(own + Vector3.UnitY * .025f));
        var layout = view.Layout;
        for (int i = 0; i < _players.Length; i++)
        {
            if (view.Poses[i].Rotation == default || (layout.LargeWorld && !view.Scoped[i]))
            {
                _players[i].Position = new Vector3(0, -100, 0);
                continue;
            }
            _players[i].Position = view.Poses[i].Position + Vector3.UnitY * (_avatarLift + .045f * MathF.Abs(MathF.Sin(time * 9.82f + i * .785f)));
            _players[i].Rotation = view.Poses[i].Rotation;
        }

        int lights = 0;
        for (int i = layout.Players; i < layout.ActiveEntities; i++)
        {
            if (!view.Scoped[i])
            {
                if (_instances[i] != 0)
                {
                    _scene.RemoveInstance(_instances[i]);
                }

                _instances[i] = 0;
                continue;
            }
            var pos = view.Poses[i].Position;
            Matrix4x4 matrix;
            if (i < layout.FirstCrystal)
            {
                Vector3 d = pos - _previous[i];
                _previous[i] = pos;
                var rot = Quaternion.CreateFromYawPitchRoll(MathF.Atan2(d.X, d.Z),
                    -MathF.Atan2(d.Y, MathF.Sqrt(d.X * d.X + d.Z * d.Z)), 0);
                matrix = Matrix4x4.CreateScale(.075f, .075f, .43f) * Matrix4x4.CreateFromQuaternion(rot);
                if (lights < 16)
                {
                    var color = i % 2 == 0 ? new Vector3(1, .23f, .04f) : new Vector3(.03f, .58f, 1);
                    _scene.PointLights[lights++] = PointLight.Create(pos, 4, color, 5);
                }
            }
            else if (i < layout.FirstDrone)
            {
                matrix = Matrix4x4.CreateScale(.15f, .35f, .15f) * Matrix4x4.CreateFromYawPitchRoll(time * 2 + i, .6f, .7f);
            }
            else
            {
                matrix = Matrix4x4.CreateScale(.33f, .075f, .15f) * Matrix4x4.CreateRotationY(time * 3 + i);
            }
            matrix.Translation = pos;
            if (_instances[i] == 0)
            {
                var material = i >= layout.FirstDrone ? _rose : i >= layout.FirstCrystal ? _mint : i % 2 == 0 ? _gold : _cyan;
                _instances[i] = _scene.AddInstance(i < layout.FirstCrystal ? _orb : _cube, material, matrix);
            }
            else
            {
                _scene.UpdateTransform(_instances[i], matrix);
            }
        }
        _scene.PointLightCount = lights;
        if (layout.IsIsland)
        {
            DrawProps(view);
        }
    }

    private void DrawProps(View view)
    {
        for (int i = 0; i < _props.Length; i++)
        {
            ref var instance = ref _props[i];
            ref readonly var sample = ref view.Props[i];
            if (instance.Entity == sample.Id && instance.State == sample.Prop)
            {
                continue;
            }
            if (instance.Entity.IsValid)
            {
                _scene.RemoveInstance(instance.Body);
                _scene.RemoveInstance(instance.Detail);
                instance = default;
            }
            if (!sample.Id.IsValid)
            {
                continue;
            }

            int kind = sample.Prop.Kind;
            (Vector3 body, Vector3 detail) = kind switch
            {
                0 => (new Vector3(3.8f, 2.2f, .45f), new Vector3(4, .21f, .62f)),
                1 => (new Vector3(.45f, 2.8f, .45f), new Vector3(1.4f, 1.7f, 1.4f)),
                2 => (new Vector3(1.35f, .8f, .8f), new Vector3(1.4f, .15f, .85f)),
                _ => (new Vector3(.8f, .22f, .8f), new Vector3(.32f, .5f, .32f))
            };
            body.Y *= .45f + .55f * sample.Prop.Health / 8;
            var transform = Matrix4x4.CreateFromQuaternion(sample.Pose.Rotation) * Matrix4x4.CreateTranslation(sample.Pose.Position);
            instance.Entity = sample.Id;
            instance.State = sample.Prop;
            instance.Body = _scene.AddInstance(_cube, _islandMaterials[2 * kind],
                Matrix4x4.CreateScale(body) * Matrix4x4.CreateTranslation(0, body.Y / 2, 0) * transform);
            instance.Detail = _scene.AddInstance(kind == 1 ? _orb : _cube, _islandMaterials[2 * kind + 1],
                Matrix4x4.CreateScale(detail) * Matrix4x4.CreateTranslation(0, body.Y + detail.Y / 2, 0) * transform);
        }
    }
}
