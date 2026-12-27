using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Platform;
using Aibou.Rendering;
using Aibou.Rendering.Outdoors;
using Aibou.VFX;
using static System.MathF;
using Material = Aibou.Content.AssetHandle<Aibou.Content.Assets.AibouMaterial>;

namespace RendererShowcase;

internal sealed class Court
{
    private readonly RenderScene _scene;
    private readonly Firefly _rig;
    private readonly AssetHandle<AibouMesh> _cube;
    private readonly Material _gold, _jade, _amber, _mint;
    private readonly uint[] _sparks = new uint[14];
    private readonly ParticleEmitter _motes = new(new VFXEmitterDescriptor
    {
        MaxParticles = 14, EmissionRate = 0, WorldSpace = false, Shape = VFXEmitterShape.Box,
        ShapeExtents = new(1.65f, .65f, 1.2f), Gravity = new(0, .16f, 0), TurbulenceStrength = .14f,
        MinLifetime = 1.4f, MaxLifetime = 3f, MinSpeed = .05f, MaxSpeed = .24f,
        MinSize = .022f, MaxSize = .048f
    });
    private Vector3 _position;
    private float _yaw, _heading, _time, _lift;
    private float _distance = 5;

    public Court(RenderScene scene, ContentManager content, Firefly rig)
    {
        _scene = scene;
        _rig = rig;
        _cube = content.RegisterMesh(Geometry.Cube());
        Material Paint(string name, Vector3 color, float rough, float metal = 0, float glow = 0,
            bool toon = false, bool tile = false)
        {
            var m = new AibouMaterial
            {
                Name = name,
                ShadingModel = toon ? MaterialShadingModel.MToon : MaterialShadingModel.PbrMetallicRoughness,
                Vectors =
                {
                    [MaterialParameterNames.BaseColor] = new(color, 1),
                    [MaterialParameterNames.Emissive] = new(color * glow, 1),
                    [MaterialParameterNames.ShadeColor] = new(color * .42f, 1)
                },
                Scalars =
                {
                    [MaterialParameterNames.Metallic] = metal,
                    [MaterialParameterNames.Roughness] = rough,
                    [MaterialParameterNames.Toony] = .88f
                }
            };
            if (tile)
            {
                m.Textures[MaterialParameterNames.BaseColor] = content.RegisterTexture(Inlay());
            }
            return content.RegisterMaterial(m);
        }

        _gold = Paint("Brass", new(.95f, .53f, .14f), .22f, .87f);
        _jade = Paint("Jade", new(.025f, .26f, .29f), .3f, .46f);
        _amber = Paint("Honey", new(1, .3f, .045f), .4f, glow: 4);
        _mint = Paint("Wisp", new(.07f, .91f, 1), .25f, glow: 3);
        var tile = Paint("Lapis inlay", new(.32f, .51f, .71f), .21f, .42f, tile: true);
        var enamel = Paint("Saffron", new(1, .46f, .06f), .45f, toon: true);
        var glass = Paint("Obsidian", new(.009f, .015f, .045f), .16f, .38f);
        var wing = Paint("Opal", new(.42f, .88f, 1), .3f, glow: .22f, toon: true);

        scene.Camera.FovYRadians = .69f;
        scene.SunLight = new DirectionalLight
        {
            Direction = Vector3.Normalize(new Vector3(.6f, -1, -.55f)),
            Color = new(1, .84f, .7f), Intensity = 3.6f, CastsShadows = true
        };
        scene.Sky.SkyIntensity = .42f;
        scene.Sky.IblIntensity = .37f;
        scene.Atmosphere.Enabled = true;
        scene.Atmosphere.SolarLux = 2;
        scene.Atmosphere.FogExtinction = .005f;
        scene.Atmosphere.SkyScatterStrength = .35f;
        scene.Atmosphere.MaxDistance = 40;
        scene.Atmosphere.Steps = 8;
        scene.Exposure = 1;
        scene.VignetteStrength = .22f;
        scene.PointLights[scene.PointLightCount++] = PointLight.Create(new(0, 1, 0), 3, new(.08f, .72f, 1), 2);
        static float Bed(double x, double z) => (float)(-.23 + .13 * Math.Cos(x * Math.PI + z * Math.PI));
        var pool = new WaterSurface().WithWaves(.045f).WithFoam(.085f, new(.34f, .92f, 1))
            .WithOptics(new(.025f, .21f, .25f), new(.008f, .055f, .16f), 2.5f);
        var water = content.RegisterMaterial(pool.CreateMaterial("Court pools"));
        var bed = content.RegisterMesh(OutdoorTerrain.CreateTile(0, 0, 2, 6, Bed));
        var reeds = content.RegisterMesh(OutdoorFoliage.CreateTile(0, 0, 2, 7, 51, Bed));
        var poolGrid = content.RegisterMesh(pool.CreateTile(0, 0, 2, 12, -.055f, Bed));
        for (int x = -3; x <= 3; x++)
        {
            for (int z = -3; z <= 3; z++)
            {
                if (Abs(x) == 1 && z is 0 or -1)
                {
                    Matrix4x4 origin = Matrix4x4.CreateTranslation(2 * x - 1, 0, 2 * z - 1);
                    scene.AddInstance(bed, _jade, origin);
                    scene.AddInstance(reeds, _jade, origin * Matrix4x4.CreateTranslation(0, .12f, 0));
                    scene.AddInstance(poolGrid, water, origin);
                    continue;
                }
                Block(tile, new(2 * x, -.11f, 2 * z), new(1.993f, .22f, 1.993f));
            }
        }
        for (int i = 0; i < 16; i++)
        {
            if (i == 12)
            {
                continue;
            }
            float a = Tau * i / 16;
            Vector3 p = new(5.8f * Cos(a), 0, 5.8f * Sin(a));
            float h = i % 2 == 0 ? 1.5f : 2.9f;
            Block(_jade, p + Vector3.UnitY * h / 2, new(.53f, h, .53f));
            Block(_gold, p + Vector3.UnitY * h, new(.75f, .14f, .75f));
            Block(_amber, p + Vector3.UnitY * (h + .35f), new(.43f, .58f, .43f));
            Block(_gold, p + Vector3.UnitY * (h + .69f), new(.61f, .12f, .61f));
            scene.PointLights[scene.PointLightCount++] = PointLight.Create(p * .86f + Vector3.UnitY * (h + .35f),
                4, new(1, .24f, .055f), 5);
        }
        for (int i = 0; i < 48; i++)
        {
            float a = Tau * i / 48;
            Vector3 p = new(2.4f * Cos(a), 1.72f + 2.4f * Sin(a), -4.35f);
            if (p.Y < -.2f)
            {
                continue;
            }
            Block(_gold, p, new(.31f, .3f, .32f), a);
            Block(i % 4 == 0 ? _amber : _mint, p + Vector3.UnitZ * .18f, new(.09f, .275f, .04f), a);
        }

        Geometry shell = new(), visor = new(), eyes = new(), fins = new(), trim = new();
        shell.Oval(new(0, 1.36f, 0), new(.54f, .48f, .46f), slices: 24);
        shell.Oval(new(0, .74f, 0), new(.32f, .36f, .32f), slices: 16);
        visor.Oval(new(0, 1.35f, .27f), new(.475f, .335f, .285f), slices: 24);
        trim.Oval(new(0, .91f, 0), new(.37f, .11f, .36f));
        eyes.Oval(new(0, .56f, .04f), new(.27f, .17f, .29f));
        foreach (int s in new[] { -1, 1 })
        {
            eyes.Oval(new(s * .173f, 1.37f, .532f), new(.065f, .128f, .036f));
            trim.Oval(new(s * .205f, 1.87f, 0), new(.024f, .22f, .024f));
            eyes.Oval(new(s * .205f, 2.075f, 0), new(.074f));
            trim.Oval(new(s * .5f, 1.32f, 0), new(.1f, .185f, .19f));
            uint bone = s < 0 ? 1u : 2u;
            fins.Oval(new(s * .82f, 1.24f, -.18f), new(.61f, .175f, .09f), bone, 16);
            fins.Oval(new(s * .65f, 1, -.19f), new(.43f, .11f, .078f), bone);
        }
        void Skin(string name, Geometry geometry, Material material) =>
            scene.AddInstance(content.RegisterMesh(geometry.Build(name)), material, Matrix4x4.Identity, Firefly.Handle);
        Skin("Shell", shell, enamel);
        Skin("Visor", visor, glass);
        Skin("Eyes", eyes, _mint);
        Skin("Wings", fins, wing);
        Skin("Trim", trim, _gold);
        for (int i = 0; i < _sparks.Length; i++)
        {
            _sparks[i] = Block(i % 3 == 0 ? _mint : _amber, Vector3.Zero, new(.04f));
        }
        Orbit(0);
        Animate(0);
    }

    private uint Block(Material material, Vector3 p, Vector3 scale, float angle = 0) =>
        _scene.AddInstance(_cube, material, Matrix4x4.CreateScale(scale)
            * Matrix4x4.CreateRotationZ(angle) * Matrix4x4.CreateTranslation(p));

    public void AddDenseGarden()
    {
        for (int i = 0; i < 240; i++)
        {
            float a = i * 2.4f;
            float r = 2.4f + 2.8f * (i % 17) / 17;
            float h = .24f + .53f * (1 + Sin(i * 1.7f));
            Vector3 root = new(r * Cos(a), 0, r * Sin(a));
            Block(i % 4 == 0 ? _gold : _jade, root + Vector3.UnitY * h / 2, new(.12f, h, .12f));
            Block(i % 3 == 0 ? _amber : _mint, root + Vector3.UnitY * h, new(.115f), PI / 4);
        }
    }

    public void Orbit(float yaw)
    {
        _yaw = yaw;
        _scene.Camera.Target = _position + new Vector3(0, 1.13f, 0);
        _scene.Camera.Position = _scene.Camera.Target + new Vector3(Sin(yaw), .26f, Cos(yaw)) * _distance;
    }

    public void Animate(float t, float dt = 1f / 60f)
    {
        Vector3 offset = _position + Vector3.UnitY * (_lift + .1f * Sin(t * 4));
        _rig.Fly(t, offset, _heading + .22f * Sin(t * 2));
        _scene.PointLights[0].Position = offset + new Vector3(0, .45f, .25f);
        _motes.Step(dt);
        _motes.Emit(_sparks.Length - _motes.ActiveCount);
        for (int i = 0; i < _sparks.Length; i++)
        {
            ref readonly var mote = ref _motes.ActiveParticles[i];
            Vector3 p = offset + Vector3.UnitY + Vector3.Transform(mote.Position, Matrix4x4.CreateRotationY(t));
            _scene.UpdateTransform(_sparks[i], Matrix4x4.CreateScale(mote.Size)
                * Matrix4x4.CreateRotationZ(mote.Rotation) * Matrix4x4.CreateTranslation(p));
        }
    }

    public void Play(IInputState input, float dt)
    {
        int Axis(KeyCode plus, KeyCode minus) => (input.IsKeyDown(plus) ? 1 : 0) - (input.IsKeyDown(minus) ? 1 : 0);
        _yaw += Axis(KeyCode.Right, KeyCode.Left) * dt * 1.6f;
        _distance = Math.Clamp(_distance + Axis(KeyCode.Down, KeyCode.Up) * dt * 3, 3, 7);
        Vector3 direction = new(Axis(KeyCode.D, KeyCode.A), 0, Axis(KeyCode.S, KeyCode.W));
        if (direction != Vector3.Zero)
        {
            direction = Vector3.Transform(Vector3.Normalize(direction), Matrix4x4.CreateRotationY(_yaw));
            _position += direction * (dt * 3);
            if (_position.LengthSquared() > 9)
            {
                _position = Vector3.Normalize(_position) * 3;
            }
            _heading = Atan2(direction.X, direction.Z);
        }
        _lift = Math.Clamp(_lift + (input.IsKeyDown(KeyCode.Space) ? dt : -dt) * 2, 0, .85f);
        Orbit(_yaw);
        Animate(_time += dt, dt);
    }

    private static AibouTexture Inlay()
    {
        const int size = 128;
        byte[] pixels = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float u = Abs(x - 63.5f), v = Abs(y - 63.5f);
                bool border = Max(u, v) is > 58 and < 60 || Abs(u + v - 55) < 1 || u + v < 6;
                int k = (y * size + x) * 4;
                pixels[k] = border ? (byte)250 : (byte)(54 + 12 * Sin(x * .12f + y * .19f));
                pixels[k + 1] = border ? (byte)203 : (byte)101;
                pixels[k + 2] = border ? (byte)125 : (byte)137;
                pixels[k + 3] = 255;
            }
        }
        return new AibouTexture { Width = size, Height = size, RgbaPixels = pixels };
    }
}
