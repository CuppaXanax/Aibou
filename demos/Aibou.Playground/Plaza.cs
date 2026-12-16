using System.Numerics;
using Aibou.Physics;
using static System.MathF;
using static System.Numerics.Matrix4x4;
using static System.Numerics.Vector3;
using static Aibou.Playground.Form;
using static Aibou.Playground.Paint;

namespace Aibou.Playground;

enum Form { Box, Ball, Drum, Ring, Disc, Cone }
enum Paint
{
    Ink, Marine, Steel, China, Paper, Concrete, Paving, Gold, Scarlet, Brick, Salmon, Peach,
    Lagoon, Pool, Glass, Lawn, Leaf, Lime, Pine, PineLight, Bark, Cedar, Sand, Blossom, Petal,
    Lilac, Jelly, Cloud, Hill, Mist, Lamp, Cyan, Amber, Pink, Ice, Water, Azure, Sunset, Ray, Flux,
    BlueWindow, OrangeWindow
}

readonly record struct Model(Form Form, Paint Paint, Matrix4x4 World);

sealed class Plaza
{
    readonly IPhysicsWorld3D world;
    public readonly List<Model> Scenery = [];
    public readonly HashSet<PhysicsBodyHandle> Panels = [];
    public const float Floor = 3.8f;
    public const int Storeys = 5;

    public PhysicsBodyHandle Solid(Vector3 p, Vector3 half, Paint paint, bool panel = true, float pitch = 0)
    {
        var q = Quaternion.CreateFromAxisAngle(UnitX, pitch);
        Scenery.Add(new(Box, paint, CreateScale(half) * CreateFromQuaternion(q) * CreateTranslation(p)));
        var id = world.CreateBody(RigidBody3DDesc.StaticBox(p, half) with { Rotation = q });
        if (panel)
        {
            Panels.Add(id);
        }

        return id;
    }

    readonly List<Model> fixtures = [];
    public PhysicsBodyHandle FixtureBody { get; private set; }

    void Art(Form form, Paint paint, float x, float y, float z, float w, float h, float d,
        float roll = 0, float yaw = 0, float pitch = 0, bool solid = true)
    {
        var piece = new Model(form, paint, CreateScale(w, h, d) * CreateFromYawPitchRoll(yaw, pitch, roll) * CreateTranslation(x, y, z));
        Scenery.Add(piece);
        if (solid)
        {
            fixtures.Add(piece);
        }
    }

    void BakeFixtures()
    {
        // Reuse the actual outward triangles, including angled branches, rail caps
        // and the hollow pond rim. Portal-ready panels keep separate body handles.
        var prototypes = fixtures.Select(p => p.Form).Distinct().ToDictionary(form => form, Studio.Mesh);
        List<Vector3> vertices = [];
        List<uint> indices = [];
        foreach (var piece in fixtures)
        {
            var mesh = prototypes[piece.Form];
            uint start = (uint)vertices.Count;
            foreach (var v in mesh.Vertices)
            {
                vertices.Add(Transform(v.Position, piece.World));
            }

            foreach (uint i in mesh.Indices)
            {
                indices.Add(start + i);
            }
        }
        FixtureBody = world.CreateTriangleMeshBody(vertices.ToArray(), indices.ToArray(), Zero, Quaternion.Identity);
        fixtures.Clear();
    }

    public Plaza(IPhysicsWorld3D physics)
    {
        world = physics;
        Solid(new(0, -.6f, 0), new(32, .6f, 28), Concrete);
        Solid(new(0, 2, -27), new(32, 2, .5f), Paper);
        Solid(new(0, 2, 27), new(32, 2, .5f), Paper);
        for (int i = -5; i <= 5; i++)
        {
            Art(Box, Paving, i * 4, .005f, 0, .022f, .005f, 26, solid: false);
            Art(Box, Paving, 0, .005f, i * 4, 28, .005f, .022f, solid: false);
        }
        for (int s = -1; s <= 1; s += 2)
        {
            Solid(new(s * 31, 2, 0), new(.5f, 2, 27), Paper);
            Art(Box, Marine, s * 31, 4, 0, .59f, .18f, 27);
            Art(Box, Marine, 0, 4, s * 27, 31, .18f, .59f);
            Art(Box, Lawn, s * 24, .012f, 1, 6.48f, .015f, 25, solid: false);
            Art(Box, Lawn, s * 11, .015f, 20, 6.5f, .014f, 5.9f, solid: false);
            Tower(s);
            Alcove(s);
            Solid(new(s * 4.5f, 2.3f, -3.8f), new(2.35f, 2.3f, .16f), Paper);
            Art(Box, s < 0 ? Marine : Brick, s * 4.5f, 4.64f, -3.8f, 2.49f, .13f, .29f);
            for (int j = -1; j <= 1; j += 2)
            {
                Art(Box, s < 0 ? Cyan : Gold, s * 4.5f + 2.23f * j, 2.3f, -3.625f, .064f, 2.3f, .023f);
            }

            for (int i = 0; i < 6; ++i)
            {
                int z = i * 8 - 20;
                if (z != -4)
                {
                    Tree(s * (i % 2 == 0 ? 25 : 20), z, i % 3 != 0);
                }

                Art(Ball, Leaf, s * 29, .7f, z, 2, 1.2f, 4.7f);
                Art(Ball, Lime, s * 28, .47f, z + 1, 1.7f, .92f, 2.1f);
            }
            Tree(s * 7.5f, -11.8f, true);
            Tree(s * 11, 21, false);
            Tree(s * 17.7f, 4.5f, true);
            foreach (int lane in new[] { -1, 1 })
            {
                float x = 20.5f * s, z = lane * 9;
                Art(Box, Cedar, x, .53f, z, .43f, .082f, 1.62f);
                Art(Box, Cedar, x + s * .38f, .94f, z, .075f, .32f, 1.62f);
                for (int end = -1; end <= 1; end += 2)
                {
                    Art(Box, Marine, x, .25f, z + end * 1.34f, .35f, .25f, .11f);
                }

                Art(Box, Paper, x, .44f, z + lane * 2.34f, .5f, .44f, .5f);
                Art(Ball, PineLight, x, 1.06f, z + lane * 2.34f, .67f, .57f, .67f);
            }
            for (int i = 0; i < 4; i++)
            {
                float z = -10 + 8 * i;
                Art(Drum, Marine, s * 17, 2, z, .08f, 2, .08f);
                Art(Drum, Gold, s * 17, 3.8f, z, .15f, .14f, .15f);
                Art(Ball, Lamp, s * 17, 4.14f, z, .32f, .36f, .32f);
            }
            Solid(new(s * 13, 1.05f, -4.5f), new(3.2f, .18f, 4.5f), Paving, true, .27f);
            foreach (int edge in new[] { -1, 1 })
            {
                Art(Box, Gold, s * 13 + edge * 2.95f, 1.23f, -4.46f, .14f, .022f, 4.5f, pitch: .27f, solid: false);
            }

            for (int j = -1; j <= 1; ++j)
            {
                Art(Box, Paper, s * 13, 1.24f - j * .27f, -4.45f + j, 1.37f, .02f, .16f, pitch: .27f, solid: false);
            }

            for (int j = 0; j < 6; j++)
            {
                Art(Box, Gold, s * 8.2f, .018f, 1 + j * 2.3f, .055f, .006f, .81f, solid: false);
            }
        }
        Art(Drum, Water, 0, .123f, -10, 5.6f, .105f, 5.6f, solid: false);
        Art(Ring, Paper, 0, .18f, -10, 6.12f, 2.1f, 6.12f);
        Art(Ring, Pool, 0, .22f, -10, 5.58f, .6f, 5.58f);
        Art(Ring, Gold, 0, .017f, 2, 2.75f, .14f, 2.75f, solid: false);
        Art(Ring, Paper, 0, .018f, 2, 2.22f, .14f, 2.22f, solid: false);
        // Flowers, clouds and the distant skyline aren't playable solids.
        var rng = new Random(17);
        for (int i = 0; i < 140; ++i)
        {
            float x = (18 + rng.NextSingle() * 10) * (i % 2 == 0 ? 1 : -1);
            float z = rng.NextSingle() * 48 - 24;
            Art(Cone, i % 3 == 0 ? Lime : Leaf, x, .23f, z, .12f, .3f, .08f, .42f, solid: false);
            Art(Ball, i % 3 == 0 ? Petal : Gold, x + .1f, .42f, z, .1f, .1f, .1f, solid: false);
        }
        for (int i = 0; i < 32; i++)
        {
            var (s, c) = SinCos(MathF.Tau * i / 32);
            float h = rng.NextSingle();
            Art(Ball, i % 3 == 0 ? Hill : Mist, 78 * c, -5, 78 * s, 20, 14 + 23 * h, 22, solid: false);
            Art(Box, i % 3 == 0 ? Glass : Mist, 51 * c, 0, 51 * s, 4, 5 + 12 * h, 4, solid: false);
            for (int j = -1; j <= 1; j++)
            {
                Art(Ball, Cloud, 94 * c + j * 6, 27 + 32 * h, 94 * s,
                    9, j == 0 ? 6 : 3, 7, solid: false);
            }
        }
        BakeFixtures();
    }

    void Tree(float x, float z, bool sakura)
    {
        Art(Drum, Bark, x, 1.9f, z, .24f, 1.87f, .24f);
        foreach (int side in new[] { -1, 1 })
        {
            Art(Drum, Bark, x + side * .78f, 3.1f, z, .14f, 1.22f, .14f, -.76f * side);
        }

        for (int i = 0; i < 7; ++i)
        {
            var (s, c) = SinCos(i * 2.4f);
            float r = i == 6 ? 0 : 1.46f;
            Art(Ball, sakura ? (i % 2 == 0 ? Petal : Blossom) : (i % 2 == 0 ? PineLight : Pine),
                x + c * r, i == 6 ? 5.9f : 4.52f + .49f * s, z + s * r, 1.86f, 1.37f, 1.85f);
        }
    }

    void Tower(int s)
    {
        float x = 12 * s, top = Storeys * Floor;
        var accent = s == -1 ? Salmon : Lagoon;
        var shade = s == -1 ? Brick : Marine;
        float halfWall = (top - .28f) * .5f;
        Solid(new(x, halfWall, -24), new(6, halfWall, .22f), shade);
        foreach (int side in new[] { -1, 1 })
        {
            Solid(new(x + 5.8f * side, halfWall, -20), new(.21f, halfWall, 4), accent);
            Art(Box, Paper, x + side * 5.92f, halfWall, -15.91f, .22f, halfWall, .24f);
        }
        for (int level = 0; level < Storeys; level++)
        {
            float y = level * Floor;
            Solid(new(x, y + Floor - .14f, -19.7f), new(6.32f, .14f, 4.8f), Paper);
            Art(Box, shade, x, y + Floor - .35f, -14.95f, 6.3f, .07f, .12f);
            Solid(new(x - 2, y + 1.74f, -16), new(3.6f, 1.75f, .22f), accent);
            Solid(new(x + 5, y + 1.74f, -16), new(.61f, 1.75f, .22f), accent);
            Solid(new(x - 1, y + 1.74f, -21.5f), new(.14f, 1.75f, 2.24f), Paper);
            for (int i = 0; i < 3; ++i)
            {
                float u = x - 4.4f + i * 2.4f;
                Art(Box, shade, u, y + 1.91f, -15.71f, .99f, 1.19f, .1f);
                Art(Box, Glass, u, y + 1.91f, -15.58f, .91f, 1.08f, .045f);
                Art(Box, Paper, u, y + 1.91f, -15.5f, .042f, 1.09f, .035f);
                Art(Box, Paper, u, y + .77f, -15.51f, 1.08f, .077f, .16f);
                Art(Box, Pool, u + .21f, y + 2.7f, -15.524f, .2f, .07f, .015f, .55f);
            }
            Art(Box, Lamp, x + 2.9f, y + 3.26f, -19.65f, 1.3f, .07f, .1f);
            Art(Box, shade, x + 2.95f, y + 3.1f, -15.9f, 1.4f, .41f, .14f);
            Art(Box, Gold, x + 2.95f, y + 3.1f, -15.65f, .88f, .08f, .06f);
            if (level == 0)
            {
                continue;
            }

            Solid(new(x, y + .48f, -15.11f), new(5.94f, .46f, .082f), shade, false);
            Art(Box, Gold, x, y + .96f, -15.12f, 6, .04f, .1f);
        }
        for (int i = 0; i <= Storeys; ++i)
        {
            float y = i * Floor;
            Art(Drum, Marine, x + 3, y + .03f, -19, 1.3f, .04f, 1.3f);
            Art(Ring, Cyan, x + 3, y + .08f, -19, 1.24f, .64f, 1.24f);
            for (int a = -1; a <= 1; a += 2)
            {
                Art(Box, Paper, x + 3 + .29f * a, y + .082f, -19, .4f, .02f, .12f, yaw: -.64f * a);
            }
        }
        Art(Drum, shade, x - 2.5f, top + 1.5f, -20, 1.7f, 1.5f, 1.7f);
        Art(Cone, Gold, x - 2.5f, top + 3.4f, -20, 1.93f, .55f, 1.93f);
        Art(Drum, Marine, x + 5, top + 2, -16, .075f, 2, .075f);
        Art(Box, accent, x + 6.38f, top + 3, -16, 1.34f, .83f, .05f);
        Art(Ball, Paper, x + 6.38f, top + 3, -15.94f, .5f, .5f, .04f);
    }

    void Alcove(int s)
    {
        var color = s < 0 ? Ink : China;
        Solid(new(s * 27, 2.6f, 0), new(3.4f, 2.6f, .2f), color);
        Solid(new(s * 27, 5.2f, -4), new(3.4f, .16f, 4), color);
        Solid(new(s * 27, 2.6f, -8), new(3.4f, 2.6f, .2f), color);
        Solid(new(s * 30, 2.6f, -4), new(.2f, 2.6f, 4), color);
        Art(Box, color, s * 27, .035f, -4, 3.4f, .035f, 4);
        Art(Box, s < 0 ? Pink : Cyan, s * 23.55f, 5, -4, .08f, .07f, 4);
    }
}
