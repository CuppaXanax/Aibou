using System.Numerics;
using Aibou.VFX;

namespace Aibou.Benchmarks.Core;

public sealed partial class StressScene
{
    private void Candles()
    {
        _scene.SunLight.Intensity = .06f;
        _scene.Exposure = .82f;
        var wood = Static(Mat(new(.114f, .038f, .014f), .33f));
        wood.Box(new(0, -.12f, 0), new(32, .24f, 8));
        wood.Box(new(0, 3, -2.1f), new(32, 6, .16f));
        var wax = Static(Mat(new(.94f, .44f, .16f), .38f, glow: .08f));
        var wick = Static(Mat(new(.023f)));
        var fire = new SceneGeometry();
        fire.Oval(new(0, .112f, 0), new(.064f, .117f, .064f), 20, 12);
        fire.Column(new(0, .127f, 0), .204f, .06f, .002f, 20);
        var flame = Mesh(fire);
        var glow = Mat(new(1, .48f, .14f), glow: 12);
        Vector3[] tops = [new(-1.1f, 1.9f, -.29f), new(0, 2.66f, -.64f), new(1, 1.34f, -.11f), new(1.65f, .16f, 1.05f), new(0, .94f, .43f)];
        for (int i = 0; i < tops.Length; i++)
        {
            var p = tops[i];
            float r = i == 3 ? .16f : .36f;
            wax.Column(new(p.X, 0, p.Z), p.Y, r, r, 80);
            wax.Oval(p, new(r, .026f, r), 80, 12);
            wick.Column(p, .068f, .012f, .01f);
            if (i == 4)
            {
                continue;
            }

            int light = Point(p + new Vector3(0, .21f, 0), new(1, .34f, .08f), 1, 4.5f);
            int shadow = Spot(p + new Vector3(0, .22f, 0), new(0, -1, .5f), new(1, .42f, .15f), 4, 5);
            uint id = Add(flame, glow, Matrix4x4.Identity);
            _updates.Add((t, _) =>
            {
                float flicker = 1 + .09f * MathF.Sin(17 * t + light) + .05f * MathF.Sin(24 * t - light);
                _scene.PointLights[light].Intensity = 3.2f * flicker;
                _scene.SpotLights[shadow].Intensity = 8.4f * flicker;
                _scene.UpdateTransform(id, Pose(p + new Vector3(0, .057f, 0), new(1, flicker, 1)));
            });
        }
        Static(Mat(new(.87f, .68f, .4f), .41f)).Oval(new(-1.81f, .36f, .93f), new(.28f, .36f, .28f), 48, 32);
        var knot = new SceneGeometry();
        knot.Knot();
        uint jade = Add(Mesh(knot), Mat(new(.022f, .41f, .075f), .17f, .36f), Matrix4x4.Identity);
        _updates.Add((t, _) =>
        {
            _scene.UpdateTransform(jade, Pose(new(.91f, .55f, 1.32f), new(.86f), t * .63f));
            Camera(new(1.65f * MathF.Sin(t * .52f), 2.08f, 4.8f), new(0, 1.2f, 0));
        });
    }

    private void Garden()
    {
        _scene.Sky.Turbidity = 5.8f;
        _scene.SunLight.Intensity = 1.55f;
        var cliff = Static(Mat(new(.13f, .098f, .065f)));
        var moss = Static(Mat(new(.19f, .19f, .044f)));
        var path = Static(Mat(new(.54f, .45f, .35f)));
        var stone = Static(Mat(new(.29f, .235f, .188f)));
        var water = Static(Mat(new(.17f, .31f, .36f), .075f, .47f));
        var foam = Mat(new(.77f, .87f, .94f), .21f, glow: .27f);
        static float Height(float x, float z) => 7 * MathF.Exp(-.008f * (x * x + (z + 8) * (z + 8)));
        static float River(float x) => 7 + 1.54f * MathF.Sin(x * .24f);
        for (int i = -16; i <= 16; i++)
        {
            for (int j = -12; j <= 11; j++)
            {
                float x = i * 1.25f, z = j * 1.25f;
                float y = Height(x, z) + Range(-.28f, .28f);
                bool bank = MathF.Abs(z - River(x)) > 1.63f;
                cliff.Column(new(x, -11, z), 11 + (bank ? y - .27f : -.6f), 1.1f, 1.06f, 7);
                if (!bank)
                {
                    continue;
                }

                bool trail = MathF.Abs(z - 2 - 1.3f * MathF.Sin(x * .24f)) < 1.45f;
                (trail ? path : moss).Oval(new(x, y - .35f, z), new(1.34f, .48f, 1.23f), 10, 5);
                if (!trail && _random.Next(2) == 0)
                {
                    stone.Oval(new(x, y, z), new(Range(.35f, .9f), Range(.23f, .83f), .68f), 9, 6);
                }
            }
        }

        for (int i = -40; i <= 40; i++)
        {
            float x = i * .5f;
            water.Box(new(x, .48f, River(x)), new(.51f, .15f, 4.1f));
        }
        water.Box(new(-20.84f, .48f, River(-20)), new(1.22f, .15f, 3.8f));
        water.Box(new(-21.32f, -4.3f, River(-20)), new(.26f, 9.6f, 3.8f));
        var droplet = new SceneGeometry();
        droplet.Oval(Vector3.Zero, Vector3.One, 8, 5);
        var spray = Mesh(droplet);
        Particles(spray, foam, new(-21.51f, .6f, River(-20)), new(.1f, .56f, .14f), new VFXEmitterDescriptor
        {
            Shape = VFXEmitterShape.Box,
            ShapeExtents = new(.1f, .21f, 1.84f),
            MaxParticles = 512,
            MinLifetime = 1.5f,
            MaxLifetime = 1.5f,
            MinSpeed = 0,
            MaxSpeed = .23f,
            Gravity = new(-.32f, -9, 0),
            MinSize = .33f,
            MaxSize = 1.27f
        });
        for (int i = 0; i < 320; i++)
        {
            float phase = Range(0, 40), z = Range(-1.51f, 1.51f);
            uint id = Add(spray, foam, Matrix4x4.Identity);
            _updates.Add((t, _) =>
            {
                float x = 20 - (t * 4 + phase) % 40;
                _scene.UpdateTransform(id, Pose(new(x, .57f, River(x) + z), new(.27f, .039f, .091f)));
            });
        }
        var bark = Static(Mat(new(.15f, .074f, .026f)));
        SceneGeometry[] foliage = [Static(Mat(new(.58f, .102f, .024f))), Static(Mat(new(.36f, .232f, .019f))),
            Static(Mat(new(.082f, .16f, .031f))), Static(Mat(new(.49f, .18f, .035f)))];
        for (int i = 0; i < 46; i++)
        {
            float x = Range(-19, 19), z = Range(-14, 13);
            if (MathF.Abs(z - River(x)) < 2.6f || MathF.Abs(x) < 4 || MathF.Abs(z - 2) < 2)
            {
                continue;
            }

            float h = Range(2.2f, 4.8f);
            var root = new Vector3(x, Height(x, z) - .43f, z);
            bark.Column(root, h, .24f, .064f);
            var leaves = foliage[i % foliage.Length];
            for (int j = 0; j < 14; j++)
            {
                var center = root + new Vector3(Range(-1.35f, 1.35f), h + Range(-.71f, .45f), Range(-1.3f, 1.3f));
                leaves.Oval(center, new(.9f, .41f, .83f), 9, 5);
                for (int k = 0; k < 36; k++)
                {
                    leaves.Quad(center + new Vector3(Range(-.87f, .87f), Range(-.41f, .44f), Range(-.84f, .84f)),
                        new(.14f, Range(-.08f, .08f), 0), new(0, Range(0, .12f), -.13f));
                }
            }
        }
        for (int i = 0; i < 18; i++)
        {
            stone.Box(new(0, Height(0, 3 - i * .51f) + .14f, 3 - i * .51f), new(2.8f, .39f, .6f));
        }

        var bronze = Static(Mat(new(.074f, .145f, .13f), .34f, .69f));
        stone.Column(new(0, 6.8f, -8), .7f, 3, 2.68f, 36);
        bronze.Oval(new(0, 8.01f, -8), new(2.4f, .71f, 1.28f), 48, 24);
        bronze.Oval(new(0, 9.28f, -8), new(1.46f, 1.7f, .97f), 48, 32);
        bronze.Oval(new(0, 11.74f, -8), new(.91f, 1.19f, .84f), 48, 32);
        for (int s = -1; s <= 1; s += 2)
        {
            bronze.Oval(new(1.32f * s, 9.24f, -7.66f), new(.46f, 1.13f, .51f), 28, 16);
            bronze.Oval(new(.78f * s, 8.59f, -7.19f), new(.94f, .37f, .52f), 28, 16);
            path.Column(new(9 + s * 1.92f, 1, -2), 5, .23f, .23f);
        }
        for (int i = 0; i < 6; i++)
        {
            stone.Box(new(9, 6 + .18f * i, -2), new(6 - .7f * i, .21f, 3.3f - .33f * i));
        }

        _updates.Add((t, _) => Camera(new(-28 + 6 * MathF.Sin(t * .42f), 12.5f, 30), new(-3, 2.3f, 0)));
    }

    private void Castle()
    {
        _scene.SunLight.Direction = Vector3.Normalize(new Vector3(-.86f, -.23f, -.47f));
        _scene.SunLight.Color = new(1, .62f, .29f);
        _scene.Sky.IblIntensity = .37f;
        _scene.Sky.SkyIntensity = .13f;
        _scene.Exposure = .71f;
        _scene.Sky.Turbidity = 3.4f;
        var sea = Static(Mat(new(.044f, .125f, .21f), .14f, .51f));
        sea.Box(new(0, -21, 0), new(820, 2, 820));
        var field = Static(Mat(new(.174f, .147f, .049f)));
        field.Oval(new(0, -21, 0), new(83, 17, 70), 96, 52);
        field.Oval(new(0, -11, 0), new(28, 12, 26), 72, 42);
        var stone = Static(Mat(new(.58f, .391f, .19f)));
        var brick = Static(Mat(new(.45f, .31f, .14f)));
        var shade = Static(Mat(new(.015f)));
        stone.Box(new(0, 1, 0), new(17, 7, 17));
        stone.Box(new(0, 11, 0), new(8, 13, 8));
        for (int side = 0; side < 4; side++)
        {
            float yaw = side * MathF.PI / 2;
            Vector3 Face(float x, float y, float z) => Vector3.Transform(new Vector3(x, y, z), Matrix4x4.CreateRotationY(yaw));
            for (int j = 0; j < 10; j++)
            {
                stone.Box(Face(j * 1.8f - 8.1f, 4.86f, 8.1f), new(.85f, .83f, .82f), yaw);
                stone.Box(Face(j * .84f - 3.78f, 17.8f, 3.76f), new(.44f, .62f, .52f), yaw);
            }
            for (int j = 0; j < 3; j++)
            {
                for (int s = -1; s <= 1; s += 2)
                {
                    shade.Box(Face(s * 1.76f, 6.24f + j * 4, 4.04f), new(.39f, 1.36f, .12f), yaw);
                }
            }

            for (int j = 0; j < 25; j++)
            {
                for (int k = 0; k < 7; k++)
                {
                    if (_random.Next(3) == 0)
                    {
                        brick.Box(Face(k - 3 + (j % 2) * .42f, 4.9f + j * .5f, 4), new(.99f, .49f, .04f), yaw);
                    }
                }
            }
        }
        var trees = Static(Mat(new(.034f, .072f, .019f)));
        var stucco = Static(Mat(new(.8f, .68f, .5f)));
        var red = Static(Mat(new(.44f, .062f, .026f)));
        for (int i = 0; i < 460; i++)
        {
            float a = Range(0, MathF.Tau), r = Range(.39f, .96f);
            var p = new Vector3(83 * r * MathF.Cos(a), 17 * MathF.Sqrt(1 - r * r) - 22, 70 * r * MathF.Sin(a));
            stucco.Box(p + new Vector3(0, 1.6f, 0), new(3.55f, 4.6f, 3.3f));
            red.Column(p + new Vector3(0, 3.9f, 0), 1.5f, 2.72f, .09f, 8);
            for (int j = 0; j < 3; j++)
            {
                shade.Box(p + new Vector3(j - 1, 2.6f, 1.67f), new(.46f, .73f, .1f));
            }

            trees.Column(p + new Vector3(2.58f, -.56f, 0), Range(5, 10), .79f, .042f);
        }
        for (int i = 0; i < 24; i++)
        {
            float a = i * MathF.Tau / 24;
            trees.Column(new(13 * MathF.Cos(a), -2, 13 * MathF.Sin(a)), Range(6, 12), .95f, .06f, 14);
        }
        _updates.Add((t, _) => Camera(new(39 * MathF.Sin(.21f * t), 13.8f, 39 * MathF.Cos(.21f * t)), new(0, 8, 0)));
    }
}
