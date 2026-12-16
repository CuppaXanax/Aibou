using System.Numerics;
using Aibou.Content;
using Aibou.Rendering;
using Aibou.Rendering.PostProcess;
using static System.MathF;
using static System.Numerics.Matrix4x4;
using static Aibou.Playground.Form;
using static Aibou.Playground.Paint;

namespace Aibou.Playground;

sealed class Stage
{
    readonly RenderScene scene;
    readonly Studio studio;
    readonly Playground game;
    Matrix4x4 root = Identity;
    float t;
    uint mask = Studio.World;
    readonly Avatars avatars;

    public Stage(Playground game, RendererSubsystem renderer, ContentManager content, Avatars avatars)
    {
        this.game = game;
        this.avatars = avatars;
        avatars.Initialize(content, renderer.Scene);
        scene = renderer.Scene;
        studio = new(renderer, content, game.Map);
        var grade = PostProcessProfile.CreateNintendo();
        grade.BloomThreshold = 1.27f;
        grade.BloomIntensity = .16f;
        grade.VignetteIntensity = .16f;
        scene.ApplyPostProcessProfile(grade);
        scene.SunLight.Direction = Vector3.Normalize(new(-.48f, -1, -.47f));
        scene.SunLight.Color = new(1, .93f, .84f);
        scene.SunLight.Intensity = 2.05f;
        scene.SunLight.CastsShadows = true;
        scene.Sky.Turbidity = 2.2f;
        scene.Sky.IblIntensity = .61f;
        scene.Sky.SkyIntensity = .92f;
        scene.ScreenSpaceOutlineStrength = .36f;
        scene.ScreenSpaceOutlineColor = new(.025f, .036f, .09f);
        scene.Camera.NearPlane = .045f;
        scene.Camera.FarPlane = 235;
    }

    public void Turn(float angle) => root = CreateRotationY(angle) * root;

    public void Draw(Form form, Paint color, float x, float y, float z, float w, float h, float d,
        float roll = 0, float pitch = 0, float yaw = 0)
    {
        var local = CreateScale(w, h, d);
        if (roll != 0 || pitch != 0 || yaw != 0)
        {
            local *= CreateFromYawPitchRoll(yaw, pitch, roll);
        }

        studio.Draw(form, color, local * CreateTranslation(x, y, z) * root, mask);
    }

    void Line(Vector3 a, Vector3 b, float width, Paint color)
    {
        Vector3 dir = b - a;
        if (dir.LengthSquared() < 1e-8f)
        {
            return;
        }

        Vector3 up = Vector3.Normalize(dir);
        Vector3 right = Vector3.Normalize(Vector3.Cross(up, Abs(up.Z) > .99f ? Vector3.UnitX : Vector3.UnitZ));
        studio.Draw(Drum, color, CreateScale(width, dir.Length() * .5f, width) *
            CreateWorld((a + b) * .5f, Vector3.Cross(up, right), up), mask);
    }

    void Light(Vector3 pos, Vector3 color, float intensity, float range)
    {
        if (scene.PointLightCount > 30)
        {
            return;
        }

        scene.PointLights[scene.PointLightCount++] = new PointLight
        { Position = pos, Color = color, Intensity = intensity, Range = range };
    }

    public void Draw(bool overview = false)
    {
        t = game.Clock;
        scene.PointLightCount = 0;
        Vector3 shake = new Vector3(Sin(t * 143), Cos(t * 189), 0) * game.Shake * .52f;
        scene.Camera.Position = game.Eye + shake;
        scene.Camera.Target = scene.Camera.Position + game.Forward;
        scene.Camera.FovYRadians = overview ? .98f : 1.19f;
        Views();
        avatars.Update(game);
        foreach (var actor in game.Props)
        {
            if (!avatars.IsSkinned(actor))
            {
                if (actor.Twin is { } twin)
                {
                    mask = Studio.HalfMask(twin.Entry, scene.Camera.Position);
                    Prop(actor, Identity);
                    mask = Studio.HalfMask(twin.Exit, scene.Camera.Position);
                    Prop(actor, twin.Matrix);
                    mask = Studio.World;
                }
                else
                {
                    Prop(actor, Identity);
                }
            }
            else if (actor.Frozen)
            {
                root = CreateTranslation(game.Position(actor.Root));
                Draw(Ring, Ice, 0, .7f * Sin(t * 3), 0, .63f, .6f, .63f);
            }
        }
        root = Identity;
        foreach (var rope in game.Ropes)
        {
            Line(game.Position(rope.A), game.Position(rope.B), .045f, Gold);
        }

        if (game.Pending != null)
        {
            Line(game.Position(game.Pending), game.Trace().Point, .018f, Pink);
        }

        foreach (var mount in game.Mounts)
        {
            var p = game.Anchor(mount);
            if (mount.Balloon)
            {
                var tip = game.Balloon(mount);
                Line(p, tip, .019f, Ink);
                var paint = (mount.Id % 3) switch { 0 => Blossom, 1 => Lilac, _ => Jelly };
                Draw(Ball, paint, tip.X, tip.Y, tip.Z, .39f, .48f, .39f);
                Draw(Cone, paint, tip.X, tip.Y - .47f, tip.Z, .095f, .08f, .095f);
                Draw(Ball, China, tip.X - .14f, tip.Y + .17f, tip.Z + .31f, .054f, .086f, .035f);
            }
            else
            {
                var n = Vector3.Transform(mount.Axis, game.Rotation(mount.On));
                Line(p, p + n * .34f, .2f, Marine);
                Line(p + n * .29f, p + n * .41f, .24f, game.Thrust ? Amber : Gold);
                if (!game.Thrust)
                {
                    continue;
                }

                Line(p + n * .4f, p + n * (.83f + .22f * Sin(t * 68)), .14f, Lamp);
                Light(p + n, new(1, .42f, .08f), 7, 3);
            }
        }
        foreach (var s in game.Sparks)
        {
            var color = s.Hue switch
            {
                Flash.Sun => Amber,
                Flash.Mint => Jelly,
                Flash.Rose => Pink,
                Flash.Fire => s.Life > .32f ? Lamp : s.Life > .15f ? Amber : Scarlet,
                _ => Cyan
            };
            float size = s.Size * (s.Ring ? 1 : Min(1, s.Life * 5));
            Draw(s.Ring ? Ring : s.Hue == Flash.Fire ? Ball : Box, color,
                s.Point.X, s.Point.Y, s.Point.Z, size, s.Ring ? .39f : size, size, s.Ring ? 0 : s.Life * 7);
            if (s.Ring)
            {
                Light(s.Point, new(1, .55f, .13f), s.Life * 68, 7);
            }
        }
        for (int j = 0; j < 64; j++)
        {
            float phase = j * 11.33f;
            Draw(Ball, j % 2 == 0 ? Blossom : Petal, 15 * Cos(phase) + Sin(t + phase),
                (260 + j * 7.3f - t % 200) % 9, 14 * Sin(j * 9.13f) + Sin(phase + .55f * t),
                .073f, .018f, .047f, phase + t * 2, t);
        }
        if (game.Blue != null)
        {
            Portal(game.Blue, true);
        }

        if (game.Orange != null)
        {
            Portal(game.Orange, false);
        }

        if (!overview && !game.Menu)
        {
            Hand();
        }

        studio.End();
    }

    void Views()
    {
        var camera = scene.Camera;
        camera.UpdateMatrices(0, false);
        var main = RenderView.FromCamera(camera);
        // One shared D24S8: opaque court first, hand nearest, then depth-tested
        // aperture masks and stencil-limited views in the reserved middle band.
        main.Viewport = main.Viewport with { MinDepth = .52f };
        scene.Views[0] = main;
        scene.Views[1] = main with
        {
            Viewport = main.Viewport with { MinDepth = 0, MaxDepth = .05f },
            Flags = RenderViewFlags.NoMotionVectors
        };
        scene.ViewCount = 2;
        if (game.Blue is not { } blue || game.Orange is not { } orange)
        {
            return;
        }

        scene.Views[2] = main;
        scene.ViewCount = 3;
        Through(blue, orange, 1);
        Through(orange, blue, 2);

        void Through(Gate entry, Gate exit, byte stencil)
        {
            var relative = camera.Position - entry.Point;
            if (Vector3.Dot(relative, entry.Normal) <= 0 || Vector3.Dot(relative, game.Forward) > 2)
            {
                return;
            }

            var turn = entry.To(exit);
            var eye = exit.Point + Vector3.Transform(relative, turn);
            var view = CreateLookAt(eye, eye + Vector3.Transform(game.Forward, turn),
                Vector3.Transform(camera.Up, turn));
            var normal = Vector3.TransformNormal(exit.Normal, view);
            var plane = new Vector4(normal, Vector3.Dot(eye - exit.Point, exit.Normal) - .006f);
            var projection = CameraMath.CreateObliqueProjection(main.Proj, plane);
            scene.Views[scene.ViewCount++] = new RenderView
            {
                Position = eye,
                View = view,
                Proj = projection,
                ViewProj = view * projection,
                PrevViewProj = view * projection,
                StencilRef = stencil,
                Flags = RenderViewFlags.ObliqueProjection | RenderViewFlags.StencilTestEqual | RenderViewFlags.NoMotionVectors,
                Viewport = main.Viewport with { MinDepth = .06f, MaxDepth = .5f },
                CullMask = Studio.World
            };
        }
    }

    void Portal(Gate gate, bool blue)
    {
        var color = blue ? Cyan : Amber;
        root = CreateFromQuaternion(gate.Frame) * CreateTranslation(gate.Point + gate.Normal * .006f);
        bool linked = game.Blue != null && game.Orange != null;
        mask = linked ? Studio.Apertures : Studio.Main;
        Draw(Disc, linked ? blue ? BlueWindow : OrangeWindow : blue ? Azure : Sunset, 0, 0, 0, 1.18f, 1.62f, 1);
        mask = Studio.Main;
        Draw(Ring, color, 0, 0, .01f, 1.25f, .97f, 1.71f, pitch: PI / 2);
        for (int i = 0; i < 13; ++i)
        {
            var (s, c) = SinCos(i * Tau / 13 + t * (blue ? 2 : -2));
            Draw(Box, i % 2 == 0 ? Lamp : color, 1.33f * c, 1.82f * s, .055f, .065f, .039f, .06f, t * 3);
        }
        root = Identity;
        mask = Studio.World;
        Light(gate.Point + gate.Normal * .84f, blue ? new(.07f, .5f, 1) : new(1, .31f, .05f), 9, 5);
    }

    void Prop(Prop actor, Matrix4x4 space)
    {
        foreach (var part in actor.Parts)
        {
            root = CreateFromQuaternion(game.Rotation(part)) * CreateTranslation(game.Position(part)) * space;
            actor.Item.Draw(this, actor, part);
        }
    }

    void Hand()
    {
        mask = Studio.Hand;
        var tool = game.Equipped;
        float kick = game.Recoil * game.Recoil;
        var color = tool.Accent;
        root = CreateScale(.7f) * CreateRotationX(.08f + kick * .16f) * CreateRotationY(.18f) *
            CreateTranslation(.306f + .009f * Cos(game.Bob), -.222f + .007f * Sin(game.Bob) + .006f * Sin(t * 3),
                -.51f + .069f * kick) * CreateWorld(scene.Camera.Position, game.Forward, Vector3.UnitY);
        Draw(Box, Ink, 0, -.08f, .04f, .066f, .14f, .062f, -.12f);
        Draw(Box, Marine, 0, 0, 0, .105f, .089f, .162f);
        Draw(Box, Paper, 0, .04f, 0, .11f, .054f, .135f);
        Draw(Box, Ink, 0, .099f, .032f, .069f, .013f, .071f);
        for (int i = -1; i <= 1; ++i)
        {
            Draw(Box, color, 0, .116f, .03f + i * .036f, .052f - i * .009f, .006f, .008f);
        }

        Draw(Drum, Steel, 0, 0, -.227f, .093f, .118f, .093f, pitch: PI / 2);
        Draw(Drum, color, 0, 0, -.194f, .109f, .027f, .109f, pitch: PI / 2);
        int teeth = tool.Teeth;
        for (int i = 0; i < teeth; i++)
        {
            float a = i * Tau / teeth + (tool == Tool.Chaos ? t * 2 : .35f);
            var (s, c) = SinCos(a);
            var accent = tool == Tool.Portal ? (i == 0 ? Amber : Cyan) : color;
            Draw(Box, Marine, .132f * c, .132f * s, -.312f, .029f, .036f, .146f, a);
            Draw(Box, accent, .132f * c, .132f * s, -.46f, .031f, .039f, .042f, a);
        }
        if (tool == Tool.Builder)
        {
            Draw(Box, Ink, 0, .156f, -.092f, .106f, .071f, .015f);
            for (int i = 0; i <= (int)game.Mode; i++)
            {
                Draw(Box, color, -.068f + i * .034f, .156f, -.074f, .01f, .042f, .003f);
            }
        }
        var muzzle = Vector3.Transform(new Vector3(0, 0, -.43f), root);
        Draw(Ball, color, 0, 0, -.43f, .066f, .066f, .066f);
        if (game.Held != null)
        {
            mask = Studio.Main;
            var end = game.Position(game.Held);
            var beam = tool == Tool.Phys ? Ray : Flux;
            if (game.HeldThrough is { } route)
            {
                var virtualEnd = route.Reverse.Map(end);
                float start = route.Entry.Signed(muzzle), span = start - route.Entry.Signed(virtualEnd);
                var through = Vector3.Lerp(muzzle, virtualEnd, span > 0 ? Math.Clamp(start / span, 0, 1) : 1);
                mask = Studio.World;
                Line(route.Map(through), end, .027f, beam);
                mask = Studio.Main;
                end = through;
            }
            Line(muzzle, end, .027f, beam);
            var up = Vector3.Cross(game.Right, game.Forward);
            for (int i = 0; i < 17; ++i)
            {
                var (s, c) = SinCos(i + t * 12);
                var p = Vector3.Lerp(muzzle, end, (i + t * 6) % 17 / 17f);
                p += .053f * (s * game.Right + c * up);
                studio.Draw(Ball, color, CreateScale(.018f) * CreateTranslation(p), mask);
            }
            Light(end + Vector3.UnitY, tool == Tool.Phys ? new(0, .8f, 1) : new(1, .44f, 0), 4, 3);
        }
        root = Identity;
        mask = Studio.World;
    }
}
