using System.Numerics;
using Aibou.Rendering;
using static System.MathF;
using static System.Numerics.Matrix4x4;

namespace PocketDesk;

internal sealed class Handheld
{
    readonly Assembly rocker, power, lamp;
    readonly Assembly[] keys = new Assembly[4];
    readonly Vector3[] centers = [new(3.04f, 3.38f, 2.01f), new(1.35f, 3.38f, 2.92f),
        new(-1.26f, 3.31f, 5.08f), new(.45f, 3.31f, 5.08f)];
    readonly Vector3 pivot = new(-2.42f, 3.406f, 2.27f);
    readonly float keyAngle;
    readonly float[] travel = new float[8];
    readonly RenderScene scene;
    float slide;
    static readonly Vector3 SwitchCenter = new(-2.21f, 3.316f, -7.08f);
    public const float ScreenZ = -3.78f;
    public float PlayDistance { get; }
    public float PlayTargetZ { get; }

    public static bool HitsPower(Vector3 origin, Vector3 ray)
    {
        if (ray.Y >= 0 || origin.Y < SwitchCenter.Y)
        {
            return false;
        }
        var delta = origin + ray * ((SwitchCenter.Y - origin.Y) / ray.Y) - SwitchCenter;
        return Abs(delta.X) <= .76f && Abs(delta.Z) <= .36f;
    }

    public byte Pick(Vector3 origin, Vector3 ray)
    {
        if (ray.Y >= 0 || origin.Y < 3.2f)
        {
            return 0;
        }
        Vector2 Offset(Vector3 center, float height)
        {
            var p = origin + ray * ((center.Y + height - origin.Y) / ray.Y) - center;
            return new(p.X, p.Z);
        }
        for (int i = 0; i < centers.Length; i++)
        {
            var offset = Offset(centers[i], i < 2 ? .23f : .14f);
            float radius = .68f;
            if (i >= 2)
            {
                offset = Vector2.Transform(offset, Matrix3x2.CreateRotation(keyAngle));
                offset.X -= Math.Clamp(offset.X, -.475f, .475f);
                radius = .232f;
            }
            if (offset.LengthSquared() < radius * radius)
            {
                return (byte)(1 << (i + 4));
            }
        }
        var d = Offset(pivot, .21f);
        if (Max(Abs(d.X), Abs(d.Y)) > 1.45f || Min(Abs(d.X), Abs(d.Y)) > .52f || d.LengthSquared() < .04f)
        {
            return 0;
        }
        return (byte)(Abs(d.X) > Abs(d.Y) ? (d.X > 0 ? 1 : 2) : (d.Y < 0 ? 4 : 8));
    }

    public Handheld(Parts p, RendererSubsystem renderer, Lcd lcd, bool purple)
    {
        scene = p.Scene;
        PlayDistance = purple ? 11.25f : 10.1f;
        PlayTargetZ = purple ? ScreenZ + .12f : ScreenZ;
        keyAngle = purple ? 0 : .44f;
        if (purple)
        {
            centers[2] = new(-.69f, 3.31f, 5.02f);
            centers[3] = new(.83f, 3.31f, 5.02f);
        }
        rocker = new(scene);
        power = new(scene);
        lamp = new(scene);
        Vector3 ivory = purple ? new(.29f, .095f, .39f) : new(.57f, .55f, .481f);
        Vector3 ink = new(.027f, .031f, .19f);
        Vector3 graphite = purple ? new(.009f, .01f, .018f) : new(.061f, .059f, .084f);
        var rear = p.Finish(ivory * .79f);
        var well = p.Finish(ivory * .53f);
        var gap = p.Finish(new(.014f, .012f, .018f));
        var black = p.Finish(new(.022f, .021f, .027f), .35f);
        var rubber = p.Finish(new(.116f, .111f, .129f));
        var detail = p.Finish(new(.054f, .051f, .062f));
        var glass = p.Finish(graphite, .23f);
        var action = purple ? black : p.Finish(new(.31f, .002f, .038f), .32f);
        var bright = p.Finish(new(1, .009f, .003f), .22f, glow: 6);
        var blue = p.Finish(ink);
        var pink = p.Finish(new(.52f, .018f, .094f));
        var lcdPaint = p.Finish(Vector3.One, surface: lcd.Surface, template: Finishes.Register(renderer, Lcd.Graph()));

        // The back plate and two rails enclose the cart, with clearance above the decal.
        p.Block(rear, 0, .22f, 0, 8.89f, .44f, 14.68f, .56f, .19f, chin: 1.76f, curvedBase: purple);
        p.Block(rear, 0, .99f, 3.16f, 8.89f, 1.12f, 8.36f, .51f, .1f, chin: 1.76f, curvedBase: purple);
        foreach (int side in new[] { -1, 1 })
        {
            p.Block(rear, side * 3.7f, .99f, -4.14f, 1.49f, 1.12f, 6.4f, .39f, .12f);
            for (int i = 0; i < 9; i++)
            {
                p.Block(well, side * 4.44f, 1, 2.21f + i * .27f, .052f, .82f, .105f);
            }
        }
        p.Block(well, 0, 1.55f, 0, 8.94f, .14f, 14.73f, .52f, .05f, chin: 1.79f, curvedBase: purple);
        if (purple)
        {
            AtomicPurple.Build(p, graphite);
        }
        else
        {
            p.Block(p.Finish(ivory), 0, 2.4f, 0, 9, 1.6f, 14.8f, .52f, .18f, chin: 1.82f);
            p.Block(well, 0, 3.2f, -6.67f, 8.93f, .017f, .067f);
            foreach (float x in new[] { -3.47f, 3.47f })
            {
                p.Block(well, x, 3.2f, -6.94f, .062f, .017f, .54f);
            }
            p.Print("OFF   ON", ivory, ink, -.74f, 3.205f, -6.99f, 1.18f, .19f);
            p.Block(gap, 0, 3.202f, -3.75f, 8.08f, .077f, 5.6f, .38f, .031f, chin: 1.04f);
            p.Block(glass, 0, 3.243f, -3.75f, 7.98f, .082f, 5.51f, .35f, .034f, chin: 1);
            for (int i = 0; i < 2; i++)
            {
                p.Block(i == 0 ? pink : blue, -2.33f, 3.291f, -6.27f + i * .12f, 2.72f, .011f, .053f);
                p.Block(i == 0 ? pink : blue, 3.22f, 3.291f, -6.27f + i * .12f, .91f, .011f, .053f);
            }
            p.Print("DOT MATRIX WITH STEREO SOUND", graphite, new(.83f), .9f, 3.29f, -6.21f, 3.48f, .17f, rough: .23f);
            p.Print("AIBOU", ivory, ink, -3.16f, 3.205f, -.49f, 1.64f, .38f);
            p.Print("GAME BOY", ivory, ink, -.53f, 3.205f, -.54f, 3.29f, .62f);
            p.Print("DMG-01", ivory, ink, 3.27f, 3.205f, -.46f, .87f, .173f);
            p.Block(well, 2.195f, 3.212f, 2.465f, 3.84f, .091f, 1.92f, .98f, .042f, .494f);
            p.Print("PHONES", ivory, ink, 0, 3.204f, 6.96f, .92f, .17f);
        }

        p.Block(gap, SwitchCenter.X, 3.215f, SwitchCenter.Z, 1.43f, .063f, .45f, .18f);
        p.Parent = power;
        p.Block(black, 0, 0, 0, .84f, .26f, .49f, .106f, .043f);
        for (int i = -2; i <= 2; i++)
        {
            p.Block(detail, i * .137f, .132f, 0, .067f, .054f, .36f);
        }

        p.Parent = null;
        p.Block(black, 0, 3.29f, ScreenZ, 5.16f, .044f, 4.68f, .073f, .018f);
        p.Block(lcdPaint, 0, 3.313f, ScreenZ, 5, .012f, 4.5f, .018f, .002f);
        foreach (int edge in new[] { -1, 1 })
        {
            p.Block(black, edge * 2.544f, 3.324f, ScreenZ, .088f, .079f, 4.65f);
            p.Block(black, 0, 3.324f, ScreenZ + edge * 2.294f, 5.04f, .079f, .088f);
        }
        p.Print(purple ? "POWER" : "BATTERY", graphite, new(.82f), -3.27f, 3.29f, -3.93f, 1, .18f, rough: .23f);
        p.Block(gap, -3.29f, 3.294f, -4.31f, .33f, .055f, .33f, .17f);
        p.Block(p.Finish(new(.13f, .003f, .001f)), -3.29f, 3.318f, -4.31f, .223f, .062f, .223f, .12f);
        p.Parent = lamp;
        p.Block(bright, -3.29f, 3.345f, -4.31f, .226f, .061f, .226f, .12f);
        p.Parent = null;

        p.Block(well, -2.42f, 3.208f, 2.27f, 3.32f, .036f, 3.32f, 1.66f);
        p.Block(rear, -2.42f, 3.224f, 2.27f, 3.18f, .039f, 3.18f, 1.6f);
        p.Parent = rocker;
        p.Block(black, 0, 0, 0, 1.02f, .423f, 2.88f, .127f, .061f);
        for (int i = 0; i < 4; i++)
        {
            p.Local = CreateRotationY(i * PI / 2);
            if ((i & 1) == 1)
            {
                p.Block(black, 0, 0, -.95f, 1.02f, .421f, .98f, .11f, .057f);
            }

            for (int j = 0; j < 3; j++)
            {
                p.Block(detail, 0, .218f, -.81f - j * .184f, .62f, .028f, .067f);
            }
        }
        p.Local = Identity;
        p.Block(gap, 0, .212f, 0, .59f, .029f, .59f, .30f);
        p.Parent = null;
        for (int i = 0; i < 4; i++)
        {
            var v = centers[i];
            bool round = i < 2;
            float yaw = round ? 0 : keyAngle;
            p.Block(round ? gap : well, v.X, 3.258f, v.Z, round ? 1.49f : 1.56f, .053f,
                round ? 1.49f : .62f, .8f, .018f, yaw);
            if (!purple)
            {
                p.Print(i switch { 0 => "A", 1 => "B", 2 => "SELECT", _ => "START" }, ivory, ink,
                    v.X + (round ? .54f : .19f), 3.205f, v.Z + (round ? .95f : .5f), round ? .29f : 1.14f, round ? .37f : .23f, .49f);
            }
            p.Parent = keys[i] = new(scene);
            p.Block(round ? action : rubber, 0, 0, 0, round ? 1.34f : 1.36f, round ? .46f : .28f,
                round ? 1.34f : .412f, .7f, .085f, yaw);
            if (purple && round)
            {
                p.Print(i == 0 ? "A" : "B", new(.022f, .021f, .027f), new(.115f), 0, .235f, 0, .39f, .51f, rough: .35f);
            }
            p.Parent = null;
        }
        for (int i = 0; !purple && i < 6; i++)
        {
            float x = 1.59f + i * .405f, z = 6.08f - i * .216f;
            p.Block(well, x, 3.201f, z, .222f, .027f, 1.49f, .13f, .01f, -.49f);
            p.Block(gap, x, 3.215f, z, .145f, .012f, 1.353f, .08f, .004f, -.49f);
        }
        p.Block(gap, 0, 1.28f, 7.35f, .68f, .68f, .158f, .08f);
    }

    public void Animate(float dt, byte buttons, float on)
    {
        float ease = 1 - Exp(-38 * dt);
        for (int i = 0; i < 8; i++)
        {
            travel[i] += (((buttons >> i) & 1) - travel[i]) * ease;
        }

        rocker.Move(CreateRotationZ((travel[1] - travel[0]) * .128f) *
            CreateRotationX((travel[3] - travel[2]) * .128f) * CreateTranslation(pivot));
        for (int i = 0; i < 4; i++)
        {
            keys[i].Move(CreateTranslation(centers[i] - Vector3.UnitY * travel[i + 4] * (i < 2 ? .22f : .12f)));
        }

        slide += (on - slide) * (1 - Exp(-24 * dt));
        power.Move(CreateTranslation(SwitchCenter + Vector3.UnitX * ((slide - .5f) * .55f)));
        lamp.Move(CreateTranslation(0, on == 1 ? 0 : -.3f, 0));
        scene.PointLightCount = on == 1 ? 1 : 0;
        scene.PointLights[0] = new PointLight
        {
            Position = new(-3.29f, 3.59f, -4.31f),
            Color = new(1, .013f, .001f),
            Intensity = .13f,
            Range = .91f
        };
    }
}
