using System.Numerics;
using Aibou.Rendering.UI;
using Aibou.Vfx;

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
        var buildings = Static(Mat(new(.037f, .053f, .098f), .4f, .36f));
        var warm = Static(Mat(new(1, .61f, .29f), glow: 2.8f));
        var cool = Static(Mat(new(.39f, .62f, 1), glow: 2.2f));
        var signs = Neon.Select(c => Static(Mat(c, glow: 3.8f))).ToArray();
        Static(Mat(new(.032f), .27f)).Box(new(0, -.15f, -102), new(165, .3f, 260));
        for (int side = -1; side <= 1; side += 2)
        {
            for (int row = 0; row < 5; row++)
            for (int i = 0; i < 21; i++)
            {
                float x = (16 + row * 13) * side, z = 20 - i * 12;
                int floors = _random.Next(9, 35);
                buildings.Box(new(x, floors, z), new(10, floors * 2, 10));
                for (int j = 0; j < floors; j++)
                for (int col = 0; col < 7; col++)
                {
                    float offset = (col - 3) * 1.36f;
                    var windows = _random.Next(5) == 0 ? cool : warm;
                    if (_random.Next(3) == 0)
                        windows.Quad(new(x + offset, j * 2 + 1, z + 5.02f), new(.43f, 0, 0), new(0, .55f, 0));
                    if (_random.Next(3) == 0)
                        windows.Quad(new(x - side * 5.02f, j * 2 + 1, z + offset), new(0, 0, side * .43f), new(0, .55f, 0));
                }
                if (row != 0) continue;
                for (int k = 0; k < 4; k++)
                    signs[_random.Next(signs.Length)].Box(new(side * 10.8f, 3, z + k * 2.4f - 3.6f), new(.42f, 2, 2.1f));
                Point(new(side * 9.6f, 3, z), Neon[i % Neon.Length], 17, 9);
            }
        }
        var craft = new SceneGeometry();
        craft.Oval(Vector3.Zero, new(1.65f, .47f, 2.15f), 24, 14);
        craft.Box(new(0, -.15f, 0), new(4.25f, .15f, .9f));
        var hull = Mesh(craft);
        var alloy = Mat(new(.13f, .21f, .34f), .23f, .78f);
        var jet = new SceneGeometry();
        jet.Oval(new(-.68f, 0, 1.87f), new(.33f, .24f, .36f));
        jet.Oval(new(.68f, 0, 1.87f), new(.33f, .24f, .36f));
        var lamps = Mesh(jet);
        var blue = Mat(new(.17f, .65f, 1), glow: 7);
        for (int i = 0; i < 55; i++)
        {
            uint id = Add(hull, alloy, Matrix4x4.Identity), bulbs = Add(lamps, blue, Matrix4x4.Identity);
            bool hero = i == 0;
            int light = Point(default, new(.16f, .59f, 1), 24, 6);
            float x = Range(-8, 8), y = Range(2, 48), z = Range(0, 180);
            _updates.Add((t, _) =>
            {
                float travel = 24 * MathF.Sin(t * .32f);
                var p = hero ? new Vector3(0, 18 + .25f * MathF.Sin(t * 2), 4 - travel)
                    : new Vector3(x, y, 16 - (z + t * 11) % 190);
                var m = Matrix4x4.CreateTranslation(p);
                _scene.UpdateTransform(id, m);
                _scene.UpdateTransform(bulbs, m);
                _scene.PointLights[light].Position = p + Vector3.UnitZ * 2;
            });
        }
        var drop = new SceneGeometry();
        drop.Box(Vector3.Zero, new(.024f, .58f, .024f));
        Particles(Mesh(drop), Mat(new(.29f, .46f, .64f), glow: .69f), new(0, 42, -32), Vector3.One,
            new VfxEmitterDescriptor
            {
                Shape = VfxEmitterShape.Box, ShapeExtents = new(11, 3, 63), MaxParticles = 2048,
                MinSpeed = .04f, MaxSpeed = .27f, MinLifetime = 2, MaxLifetime = 2, Gravity = new(0, -19, 0),
                MinSize = .42f, MaxSize = 1.3f
            });
        _updates.Add((t, _) =>
        {
            float z = 16 - 24 * MathF.Sin(t * .32f);
            Camera(new(.4f * MathF.Sin(t), 22, z), new(0, 15, z - 48));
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
        for (int i = 0; i < 48; i++) paint.Box(new(0, .007f, 14 - i * 3.5f), new(.13f, .012f, 1.7f));
        for (int i = 0; i < 280; i++)
            puddles.Oval(new(Range(-4.4f, 4.4f), .012f, Range(-137, 14)), new(Range(.39f, 1.77f), .011f, Range(.42f, 2.1f)), 16, 4);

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
                for (int j = -4; j <= 4; j++) trim.Box(new(side * 6.82f, 1.72f, z + j * .82f), new(.1f, 3, .065f));
                for (int floor = 0; floor < (height - 6) / 3; floor++)
                for (int column = -1; column <= 1; column++)
                {
                    Vector3 p = new(6.89f * side, 5.5f + floor * 3, z + column * 2.16f);
                    (_random.Next(3) == 0 ? windows : glass).Box(p, new(.23f, 1.84f, 1.29f));
                    trim.Box(p, new(.26f, 1.84f, .04f));
                    trim.Box(p, new(.26f, .04f, 1.29f));
                }
                int index = _random.Next(neon.Length);
                var sign = neon[index];
                sign.Box(new(6.2f * side, 4.5f, z + 2.9f), new(1.46f, 2.12f, .27f));
                trim.Box(new(6.8f * side, 3.66f, z), new(.46f, .84f, 6.22f));
                for (int k = -1; k <= 1; k += 2)
                    sign.Box(new(6.55f * side, 3.66f + k * .39f, z), new(.04f, .025f, 6.22f));
                string text = labels[_random.Next(labels.Length)];
                for (int k = 0; k < text.Length; k++)
                {
                    BitmapFont8x8.GetGlyphUv(text[k], out var uv, out _);
                    for (int row = 0; row < 8; row++)
                    for (int col = 0; col < 8; col++)
                    {
                        int pixel = ((int)(uv.Y * 64) + row) * 128 + (int)(uv.X * 128) + col;
                        if (atlas[pixel * 4 + 3] == 0) continue;
                        sign.Quad(new(6.55f * side, 3.88f - row * .06f, z + side * (k * 8 + col - text.Length * 4) * .06f),
                            new(0, 0, side * .03f), new(0, .03f, 0));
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
            headlights.Box(new(.62f * s, .63f, 2.21f), new(.45f, .16f, .08f));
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
