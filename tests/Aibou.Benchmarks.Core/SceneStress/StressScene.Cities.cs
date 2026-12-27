using System.Numerics;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Rendering.UI;
using Aibou.VFX;
using Material = Aibou.Content.AssetHandle<Aibou.Content.Assets.AibouMaterial>;

namespace Aibou.Benchmarks.Core;

public sealed partial class StressScene
{
    private static readonly Vector3[] Neon =
    [
        new(1, .018f, .19f), new(.06f, .78f, 1), new(.42f, .15f, 1), new(1, .54f, .08f), new(.04f, 1, .44f)
    ];

    private void Night()
    {
        _scene.SunLight.Color = new(.23f, .35f, .73f);
        _scene.SunLight.Intensity = .32f;
        _scene.Sky.SkyIntensity = .44f;
        _scene.Sky.IblIntensity = .27f;
        _scene.Exposure = .81f;
        _scene.BloomIntensity = .095f;
    }

    private void Skyline()
    {
        Night();
        _scene.Camera.FarPlane = 720;
        _scene.Camera.FovYRadians = 1.03f;
        _scene.SunLight.Direction = Vector3.Normalize(new(-.83f, -.5f, -.53f));
        _scene.SunLight.Intensity = 1.04f;
        _scene.SunLight.Color = new(.64f, .71f, 1);
        _scene.Sky.Turbidity = 2.4f;
        _scene.Sky.IblIntensity = .62f;
        _scene.Sky.SkyIntensity = .15f;
        _scene.FogStart = 97;
        _scene.FogEnd = 515;
        _scene.FogColor = new(.18f, .24f, .39f);
        _scene.BloomIntensity = .16f;
        BuildCity();
        AirTraffic();
        _updates.Add((t, _) =>
        {
            float z = 156 - 107 * MathF.Sin(t * .14f);
            float altitude = 46 + 19 * MathF.Cos(t * .33f);
            Camera(new(2.4f * MathF.Sin(t * .47f), altitude, z), new(3, altitude - 17, z - 61));
        });
    }

    private Material[] OfficeFacades()
    {
        // Fourteen independently occupied office grids, each finished in twelve cladding tints.
        const int width = 128, height = 192;
        var materials = new Material[14 * 12];
        var noise = new Random(941);
        for (int grid = 0; grid < 14; grid++)
        {
            var color = new byte[width * height * 4];
            var metalRough = new byte[color.Length];
            var emission = new byte[color.Length];
            int mullion = 1 + grid % 3;
            for (int floor = 0; floor < 8; floor++)
            {
                for (int bay = 0; bay < 8; bay++)
                {
                    bool lit = noise.Next(10) < 2 + grid % 4;
                    int brightness = noise.Next(110, 256);
                    bool amber = noise.Next(3) != 0;
                    int blinds = noise.Next(2, 13);
                    for (int y = 0; y < 24; y++)
                    {
                        for (int x = 0; x < 16; x++)
                        {
                            int p = ((floor * 24 + y) * width + bay * 16 + x) * 4;
                            bool glass = x >= mullion && x < 16 - mullion && x != 8 && y > 2 && y < 23 - mullion * 2;
                            int stone = noise.Next(112, 139) + (y == 0 ? 40 : 0);
                            color[p] = (byte)(glass ? 28 + y : stone);
                            color[p + 1] = (byte)(glass ? 48 + y : stone);
                            color[p + 2] = (byte)(glass ? 69 + y : stone + 9);
                            metalRough[p] = 255;
                            metalRough[p + 1] = (byte)(glass ? 42 + grid * 2 : 196 + grid * 3);
                            metalRough[p + 2] = (byte)(glass ? 169 : 12);
                            if (glass && lit)
                            {
                                int light = y < blinds ? brightness / 3 : brightness;
                                emission[p] = (byte)(amber ? light : light * .57f);
                                emission[p + 1] = (byte)(light * (amber ? .77f : .82f));
                                emission[p + 2] = (byte)(amber ? light * .47f : light);
                            }
                            color[p + 3] = metalRough[p + 3] = emission[p + 3] = 255;
                        }
                    }
                }
            }

            AssetHandle<AibouTexture> Map(byte[] pixels, bool srgb) => _content.RegisterTexture(new AibouTexture
            { Width = width, Height = height, RgbaPixels = pixels, IsSrgb = srgb });
            var albedo = Map(color, true);
            var orm = Map(metalRough, false);
            var lightMap = Map(emission, true);
            for (int tint = 0; tint < 12; tint++)
            {
                var mat = new AibouMaterial { Name = $"Office {grid}:{tint}", CullMode = MaterialCullMode.Back };
                mat.SetVector(MaterialParameterNames.BaseColor, new(.42f + .18f * (tint % 4), .51f + .14f * (tint / 4),
                    .48f + .045f * tint, 1));
                mat.SetScalar(MaterialParameterNames.Roughness, 1);
                mat.SetScalar(MaterialParameterNames.Metallic, 1);
                mat.SetVector(MaterialParameterNames.Emissive, new Vector4(new Vector3(1.1f + tint * .12f), 0));
                mat.SetTexture(MaterialParameterNames.BaseColor, albedo);
                mat.SetTexture(MaterialParameterNames.MetalRough, orm);
                mat.SetTexture(MaterialParameterNames.Emissive, lightMap);
                materials[grid * 12 + tint] = _content.RegisterMaterial(mat);
            }
        }
        return materials;
    }

    private readonly record struct Tower(Shape Walls, Shape Trim, Shape Roof, Shape Equipment, Shape Lights, Shape Beacon);

    private Tower BuildTower(int style, int variant)
    {
        var walls = new SceneGeometry();
        var trim = new SceneGeometry();
        var roof = new SceneGeometry();
        var equipment = new SceneGeometry();
        var lights = new SceneGeometry();
        var beacon = new SceneGeometry();
        float y = 0, radius = 5.8f;
        void Tier(int floors, float setback)
        {
            radius -= setback;
            float h = floors * 3;
            walls.BeveledBox(new(0, y + h * .5f, 0), new(radius * 2, h, radius * 2), .94f, new(12, 24));
            for (int side = 0; side < 4; side++)
            {
                var normal = Vector3.Transform(Vector3.UnitZ, Matrix4x4.CreateRotationY(side * MathF.PI * .5f));
                var across = Vector3.Cross(Vector3.UnitY, normal);
                for (int s = -1; s <= 1; s += 2)
                {
                    var edge = normal * radius + across * s * (radius - 1);
                    trim.Box(edge + Vector3.UnitY * (y + h * .5f), new(.34f, h, .34f));
                    if (style == 2)
                    {
                        lights.Box(edge + normal * .19f + Vector3.UnitY * (y + h * .5f), new(.075f, h, .075f));
                    }
                }
                if (style == 1)
                {
                    for (int floor = 1; floor < floors; floor++)
                    {
                        float level = y + 3 * floor;
                        float yaw = side * MathF.PI * .5f;
                        var p = normal * (radius + .38f) + Vector3.UnitY * level;
                        trim.Box(p, new(7.6f, .21f, .94f), yaw);
                        equipment.Box(p + normal * .4f + Vector3.UnitY * .56f, new(7.5f, .94f, .09f), yaw);
                    }
                }
            }
            y += h;
            trim.BeveledBox(new(0, y - .22f, 0), new(radius * 2 + .55f, .44f, radius * 2 + .55f), 1);
            lights.BeveledBox(new(0, y - .5f, 0), new(radius * 2 + .25f, .12f, radius * 2 + .25f), 1);
            roof.BeveledBox(new(0, y, 0), new(radius * 2 + .19f, .09f, radius * 2 + .19f), 1);
        }

        Tier(2, 0);
        switch (style)
        {
            case 0: // Deco: stepped shoulders, fluted lantern and mast.
                Tier(5 + variant * 3, .48f);
                Tier(3, .91f);
                Tier(2, .87f);
                Tier(1, .78f);
                for (int k = -2; k <= 2; k++)
                {
                    trim.Box(new(k * .72f, y + 1, 0), new(.54f, 4.6f - MathF.Abs(k), 2.65f));
                }

                break;
            case 1:
                Tier(3 + variant, .64f);
                Tier(2 + variant, 1.1f);
                break;
            default:
                Tier(10 + variant * 5, .38f);
                for (int s = -1; s <= 1; s += 2)
                {
                    trim.Beam(new(s * 4.5f, y, 0), new(s * 1.25f, y + 8, 0), .39f, .72f);
                    lights.Beam(new(s * 4.5f, y, .42f), new(s * 1.25f, y + 8, .42f), .13f, .14f);
                }
                break;
        }
        var mast = new Vector3(0, y, 0);
        if (style == 1)
        {
            mast += new Vector3(2.75f, 0, -2.4f);
            if (variant % 2 == 0)
            {
                for (int s = -1; s <= 1; s += 2)
                {
                    trim.Beam(new(s * 1.16f, y, 0), new(s, y + 1.58f, 0), .17f, .34f);
                }

                equipment.Column(new(0, y + 1.45f, 0), 2.47f, 1.48f, 1.48f, 20);
                roof.Column(new(0, y + 3.92f, 0), .82f, 1.64f, .09f, 20);
            }
            else
            {
                roof.Column(new(0, y, 0), .31f, 3.12f, 3.12f, 28);
                for (int s = -1; s <= 1; s += 2)
                {
                    lights.Box(new(s * .83f, y + .33f, 0), new(.36f, .05f, 3.4f));
                }

                lights.Box(new(0, y + .33f, 0), new(1.74f, .05f, .34f));
            }
        }
        float spire = style == 2 ? 12 : 6;
        equipment.Column(mast, spire, .24f, .07f);
        beacon.Oval(mast + Vector3.UnitY * spire, new(.18f, .32f, .18f));
        for (int i = -1; i <= 1; i++)
        {
            var p = new Vector3(i * 1.24f, y + .4f, radius - .83f);
            equipment.Box(p, new(1.1f, .78f, 1.24f));
            roof.Column(p + Vector3.UnitY * .4f, .12f, .42f, .42f);
        }
        return new(Mesh(walls), Mesh(trim), Mesh(roof), Mesh(equipment), Mesh(lights), Mesh(beacon));
    }

    private void BuildCity()
    {
        Shape Prop(Action<SceneGeometry> build)
        {
            var g = new SceneGeometry();
            build(g);
            return Mesh(g);
        }
        var facades = OfficeFacades();
        Material[] stone = [Mat(new(.34f, .29f, .25f)), Mat(new(.21f, .24f, .31f), .38f, .43f),
            Mat(new(.58f, .51f, .41f)), Mat(new(.11f, .17f, .22f), .21f, .72f)];
        var signs = Neon.Select(c => Mat(c, glow: 3.4f)).ToArray();
        var gravel = Mat(new(.115f, .133f, .166f), .87f);
        var ridge = Static(gravel);
        for (int i = -8; i <= 8; i++)
        {
            ridge.Oval(new(i * 44, -9, -348), new(74, 93 + 24 * MathF.Cos(i * 1.6f), 71), 12, 7);
        }

        var chrome = Mat(new(.37f, .41f, .42f), .3f, .69f);
        var towers = Enumerable.Range(0, 12).Select(i => BuildTower(i % 3, i / 3)).ToArray();
        var asphalt = Mat(new(.044f, .058f, .079f), .27f);
        var concrete = Mat(new(.27f, .28f, .32f), .81f);
        var curb = Mat(new(.43f, .4f, .36f));
        var chalk = Mat(new(.84f, .81f, .71f));
        var road = Prop(g => g.Box(new(0, -.13f, 0), new(44, .26f, 44)));
        var sidewalk = Prop(g => g.BeveledBox(new(0, .1f, 0), new(33, .2f, 33), 1.42f));
        var edging = Prop(g => g.Box(new(16.52f, .14f, 0), new(.29f, .28f, 30.3f)));
        var crosswalk = Prop(g =>
        {
            for (int j = 0; j < 10; j++)
            {
                g.Box(new(17.5f + j, .014f, 14.5f), new(.48f, .025f, 2.55f));
            }

            for (int j = -2; j <= 2; j++)
            {
                g.Box(new(22, .014f, j * 4.9f), new(.16f, .025f, 2.8f));
            }
        });
        var iron = Mat(new(.095f, .13f, .16f), .3f, .75f);
        var amber = Mat(new(1, .64f, .26f), glow: 6);
        var pole = Prop(g =>
        {
            g.Column(Vector3.Zero, .77f, .26f, .17f, 8);
            g.Column(new(0, .77f, 0), 4.42f, .13f, .07f, 8);
            g.Beam(new(0, 4.76f, 0), new(1.04f, 5.53f, 0), .08f, .09f);
            g.Beam(new(0, 5.17f, 0), new(.53f, 5.56f, 0), .15f, .13f);
            g.Box(new(1.24f, 5.56f, 0), new(1.5f, .13f, .34f));
        });
        var bulb = Prop(g => g.Oval(new(1.64f, 5.46f, 0), new(.46f, .14f, .2f), 8, 4));
        var bark = Mat(new(.153f, .077f, .036f));
        Material[] leaves = [Mat(new(.063f, .23f, .105f)), Mat(new(.15f, .27f, .06f)), Mat(new(.42f, .135f, .05f))];
        var pot = Prop(g => g.BeveledBox(new(0, .15f, 0), new(1.32f, .31f, 1.32f), .21f));
        var tree = new SceneGeometry();
        var foliage = new SceneGeometry();
        tree.Column(Vector3.Zero, 3.54f, .21f, .068f, 8);
        for (int i = 0; i < 6; i++)
        {
            float angle = i * 2.4f;
            var fork = new Vector3(0, 1.14f + .31f * i, 0);
            var branch = fork + new Vector3(.84f * MathF.Cos(angle), .92f, .84f * MathF.Sin(angle));
            tree.Beam(fork, branch, .13f, .134f);
            foliage.Oval(branch, new(.86f, 1.01f, .88f), 7, 4);
        }
        foliage.Oval(new(0, 3.7f, 0), new(1.08f, 1.34f, 1.13f), 8, 5);
        var trunk = Mesh(tree);
        var canopy = Mesh(foliage);
        Material[] paint = [Mat(new(.8f, .3f, .023f), .23f, .4f), Mat(new(.42f, .02f, .048f), .23f, .5f),
            Mat(new(.72f, .76f, .8f), .28f, .46f), Mat(new(.033f, .107f, .185f), .23f, .53f)];
        var tires = Mat(new(.022f, .023f, .024f), .86f);
        var glass = Mat(new(.046f, .093f, .146f), .12f, .63f);
        var white = Mat(new(.84f, .91f, 1), glow: 7);
        var red = Mat(new(1, .026f, .016f), glow: 5);
        var car = Prop(g =>
        {
            g.BeveledBox(new(0, .59f, 0), new(1.82f, .66f, 4.26f), .21f);
            g.BeveledBox(new(0, 1.45f, -.19f), new(1.49f, .12f, 2.09f), .23f);
            g.Box(new(0, 1.14f, -.12f), new(1.65f, .58f, .11f));
        });
        var cabin = Prop(g => g.BeveledBox(new(0, 1.15f, -.19f), new(1.6f, .54f, 2.35f), .35f));
        Shape Wheels(float offset, float radius) => Prop(g =>
        {
            for (int i = 0; i < 4; i++)
            {
                g.Oval(new(i < 2 ? offset : -offset, .34f, i % 2 == 0 ? 1.32f : -1.32f), new(.14f, radius, radius), 10, 6);
            }
        });
        var wheels = Wheels(.89f, .34f);
        var hubs = Wheels(.94f, .2f);
        Shape Tail(float z) => Prop(g =>
        {
            for (int s = -1; s <= 1; s += 2)
            {
                g.Box(new(s * .56f, .71f, z), new(.38f, .17f, .09f));
            }
        });
        var front = Tail(2.13f);
        var rear = Tail(-2.13f);
        for (int row = 0; row < 12; row++)
        {
            for (int col = 0; col < 12; col++)
            {
                var block = Matrix4x4.CreateTranslation((col - 5.5f) * 44, 0, (row - 5.5f) * 44);
                Add(road, asphalt, block);
                Add(sidewalk, concrete, block);
                for (int side = 0; side < 4; side++)
                {
                    var street = Matrix4x4.CreateRotationY(side * MathF.PI / 2) * block;
                    Add(edging, curb, street);
                    // Each shared road has one owner for its stripe and zebra crossing.
                    if (side < 2)
                    {
                        Add(crosswalk, chalk, street);
                    }

                    int index = (row * 12 + col) * 4 + side;
                    var tower = towers[_random.Next(towers.Length)];
                    var lot = Pose(new(7, .2f, 7), new(1, Range(.84f, 1.17f), 1)) * street;
                    Add(tower.Walls, facades[index * 59 % facades.Length], lot);
                    Add(tower.Trim, stone[_random.Next(stone.Length)], lot);
                    Add(tower.Roof, gravel, lot);
                    Add(tower.Equipment, chrome, lot);
                    Add(tower.Lights, signs[_random.Next(signs.Length)], lot);
                    Add(tower.Beacon, red, lot);
                    for (int j = 0; j < 4; j++)
                    {
                        var garden = Pose(new(14.82f, .2f, j * 7.6f - 11.4f), new(Range(.72f, 1.11f)), Range(0, 6)) * street;
                        Add(pot, curb, garden);
                        Add(trunk, bark, garden);
                        Add(canopy, leaves[_random.Next(leaves.Length)], garden);
                    }
                    for (int s = -1; s <= 1; s += 2)
                    {
                        var lamp = Matrix4x4.CreateTranslation(16, .2f, s * 7.6f) * street;
                        Add(pole, iron, lamp);
                        Add(bulb, amber, lamp);
                        if (s == 1)
                        {
                            Point(Vector3.Transform(new Vector3(1.64f, 5.22f, 0), lamp), new(1, .57f, .24f), 89, 11);
                        }

                        var vehicle = Matrix4x4.CreateTranslation(Range(18.5f, 20), 0, s * Range(4, 11)) * street;
                        Add(car, paint[_random.Next(paint.Length)], vehicle);
                        Add(cabin, glass, vehicle);
                        Add(wheels, tires, vehicle);
                        Add(hubs, chrome, vehicle);
                        Add(front, white, vehicle);
                        Add(rear, red, vehicle);
                    }
                }
            }
        }
    }

    private void AirTraffic()
    {
        var craft = new SceneGeometry();
        craft.BeveledBox(Vector3.Zero, new(2.4f, .63f, 4.7f), .78f);
        craft.Oval(new(0, .22f, -.43f), new(.89f, .43f, 1.53f), 24, 12);
        for (int s = -1; s <= 1; s += 2)
        {
            craft.Beam(new(.8f * s, -.16f, -.67f), new(2.4f * s, .03f, 1.58f), .19f, .65f);
            craft.Beam(new(.87f * s, 0, 1.21f), new(1.27f * s, .86f, 2.04f), .17f, .57f);
        }
        var hull = Mesh(craft);
        var alloy = Mat(new(.13f, .21f, .34f), .23f, .78f);
        var jet = new SceneGeometry();
        jet.Box(new(0, 0, 2.36f), new(.8f, .14f, .08f));
        for (int s = -1; s <= 1; s += 2)
        {
            jet.Beam(new(.88f * s, .04f, -.67f), new(2.4f * s, .23f, 1.58f), .05f, .21f);
        }

        var lamps = Mesh(jet);
        var blue = Mat(new(.17f, .65f, 1), glow: 7);
        for (int i = 0; i < 55; i++)
        {
            uint id = Add(hull, alloy, Matrix4x4.Identity), bulbs = Add(lamps, blue, Matrix4x4.Identity);
            bool hero = i == 0;
            int light = Point(default, new(.16f, .59f, 1), 24, 6);
            float x = Range(-5.6f, 5.6f), y = Range(7, 39), z = Range(0, 390);
            if (i % 3 != 0)
            {
                x += i % 3 == 1 ? 44 : -44;
            }

            _updates.Add((t, _) =>
            {
                var p = hero ? new Vector3(-1.84f + .8f * MathF.Sin(t), 39 + 19 * MathF.Cos(t * .33f),
                    142 - 107 * MathF.Sin(t * .14f)) : new Vector3(x, y, 186 - (z + t * 19) % 390);
                var m = Matrix4x4.CreateRotationZ(hero ? .16f * MathF.Sin(t) : 0) * Matrix4x4.CreateTranslation(p);
                _scene.UpdateTransform(id, m);
                _scene.UpdateTransform(bulbs, m);
                _scene.PointLights[light].Position = p + Vector3.UnitZ * 2;
            });
        }
        var drop = new SceneGeometry();
        drop.Box(Vector3.Zero, new(.024f, .58f, .024f));
        Particles(Mesh(drop), Mat(new(.29f, .46f, .64f), glow: .69f), new(0, 75, 74), Vector3.One,
            new VFXEmitterDescriptor
            {
                Shape = VFXEmitterShape.Box,
                ShapeExtents = new(24, 9, 163),
                MaxParticles = 2048,
                MinSpeed = .04f,
                MaxSpeed = .27f,
                MinLifetime = 2,
                MaxLifetime = 2,
                Gravity = new(0, -19, 0),
                MinSize = .42f,
                MaxSize = 1.3f
            });
    }

    private void Street()
    {
        Night();
        var road = Static(Mat(new(.078f, .071f, .094f), .58f));
        var puddles = Static(Mat(new(.055f, .077f, .109f), .055f, .84f));
        var paint = Static(Mat(new(.69f, .49f, .15f), .44f));
        var wall = Static(Mat(new(.15f, .088f, .072f)));
        var trim = Static(Mat(new(.047f, .053f, .062f), .4f, .5f));
        var glass = Static(Mat(new(.065f, .085f, .11f), .15f, .69f));
        var windows = Static(Mat(new(1, .59f, .28f), glow: 1.5f));
        var lamps = Static(Mat(new(1, .74f, .49f), glow: 5));
        var neon = Neon.Select(c => Static(Mat(c, glow: 3.5f))).ToArray();
        road.Box(new(0, -.14f, -68), new(20, .28f, 172));
        for (int i = 0; i < 48; i++)
        {
            paint.Box(new(0, .007f, 14 - i * 3.5f), new(.13f, .012f, 1.7f));
        }

        for (int i = 0; i < 280; i++)
        {
            puddles.Oval(new(Range(-4.4f, 4.4f), .012f, Range(-137, 14)), new(Range(.39f, 1.77f), .011f, Range(.42f, 2.1f)), 16, 4);
        }

        var atlas = BitmapFont8x8.BuildAtlasRgba();
        string[] labels = ["BOOKS", "RECORDS", "TEA", "ARCADE", "KARAOKE", "AIBOU"];
        for (int side = -1; side <= 1; side += 2)
        {
            trim.Box(new(side * 6, .1f, -68), new(2, .2f, 172));
            for (int i = 0; i < 24; i++)
            {
                float z = 12 - i * 7;
                float height = Range(12, 24);
                wall.Box(new(side * 10.5f, height / 2, z), new(7, height, 6.95f));
                glass.Box(new(side * 6.94f, 1.72f, z), new(.16f, 3, 6.82f));
                for (int j = -4; j <= 4; j++)
                {
                    trim.Box(new(side * 6.82f, 1.72f, z + j * .82f), new(.1f, 3, .065f));
                }

                for (int floor = 0; floor < (height - 6) / 3; floor++)
                {
                    for (int column = -1; column <= 1; column++)
                    {
                        Vector3 p = new(6.89f * side, 5.5f + floor * 3, z + column * 2.16f);
                        (_random.Next(3) == 0 ? windows : glass).Box(p, new(.23f, 1.84f, 1.29f));
                        trim.Box(p, new(.26f, 1.84f, .04f));
                        trim.Box(p, new(.26f, .04f, 1.29f));
                    }
                }

                int index = _random.Next(neon.Length);
                var sign = neon[index];
                sign.Box(new(6.2f * side, 4.5f, z + 2.9f), new(1.46f, 2.12f, .27f));
                trim.Box(new(6.8f * side, 3.66f, z), new(.46f, .84f, 6.22f));
                for (int k = -1; k <= 1; k += 2)
                {
                    sign.Box(new(6.55f * side, 3.66f + k * .39f, z), new(.04f, .025f, 6.22f));
                }

                string text = labels[_random.Next(labels.Length)];
                for (int k = 0; k < text.Length; k++)
                {
                    BitmapFont8x8.GetGlyphUv(text[k], out var uv, out _);
                    for (int row = 0; row < 8; row++)
                    {
                        for (int col = 0; col < 8; col++)
                        {
                            int pixel = ((int)(uv.Y * 64) + row) * 128 + (int)(uv.X * 128) + col;
                            if (atlas[pixel * 4 + 3] == 0)
                            {
                                continue;
                            }

                            sign.Quad(new(6.55f * side, 3.88f - row * .06f, z + side * (k * 8 + col - text.Length * 4) * .06f),
                            new(0, 0, side * .03f), new(0, .03f, 0));
                        }
                    }
                }
                trim.Column(new(5.24f * side, .2f, z), 5, .075f, .05f);
                lamps.Box(new(4.79f * side, 5.2f, z), new(1.08f, .083f, .27f));
                Point(new(4.63f * side, 5, z), new(1, .68f, .42f), 39, 8);
                Point(new(5.6f * side, 3.85f, z + 2.9f), Neon[index], 24, 7);
            }
        }
        var taxi = new SceneGeometry();
        taxi.Box(new(0, .48f, 0), new(1.92f, .63f, 4.4f));
        taxi.Box(new(0, 1.04f, -.19f), new(1.68f, .57f, 2.43f));
        var car = Mesh(taxi);
        var yellow = Mat(new(.9f, .49f, .024f), .22f, .6f);
        var headlights = new SceneGeometry();
        for (int s = -1; s <= 1; s += 2)
        {
            headlights.Box(new(.62f * s, .63f, 2.21f), new(.45f, .16f, .08f));
        }

        var beam = Mesh(headlights);
        var white = Mat(new(1, .88f, .66f), glow: 9);
        for (int i = 0; i < 4; i++)
        {
            float offset = i * 35 + 20;
            uint id = Add(car, yellow, Matrix4x4.Identity), glow = Add(beam, white, Matrix4x4.Identity);
            int light = Spot(default, new(0, -.3f, 1), new(1, .8f, .52f), 29, 12);
            _updates.Add((t, _) =>
            {
                var pos = new Vector3(-2.25f, 0, (offset + t * 14) % 140 - 128);
                var m = Matrix4x4.CreateTranslation(pos);
                _scene.UpdateTransform(id, m);
                _scene.UpdateTransform(glow, m);
                _scene.SpotLights[light].Position = pos + new Vector3(0, .6f, 2.27f);
            });
        }
        _updates.Add((t, _) =>
        {
            float z = 10 - 44 * (.5f - .5f * MathF.Cos(.6f * t));
            Camera(new(.35f * MathF.Sin(t), 1.58f, z), new(0, 1.65f, z - 40));
        });
    }
}
