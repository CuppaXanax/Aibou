using System.Numerics;
using Aibou.Content;
using Aibou.Rendering;
using Aibou.Rendering.PostProcess;
using static System.MathF;
using static System.Numerics.Matrix4x4;
using static Bellhop.Dye;
using static Bellhop.Form;
using static Bellhop.Shift;

namespace Bellhop;

sealed class Hotel
{
    readonly RenderScene scene;
    readonly Workshop shop;
    readonly Puppet puppet;
    readonly Dye[] paper = [Gold, Mint, Coral, Lilac];
    readonly Dye[] guests = [Blush, Mint, Lilac];
    Matrix4x4 root = Matrix4x4.Identity;
    float t;
    float close = 1;

    public Hotel(RendererSubsystem renderer, ContentManager content)
    {
        scene = renderer.Scene;
        shop = new(renderer, content);
        puppet = new((_, form, dye, local) => shop.Draw(form, dye, local.ToMatrix() * root));
        var grade = PostProcessProfile.CreateNintendo();
        grade.BloomIntensity = .15f;
        grade.BloomThreshold = 1.15f;
        grade.VignetteIntensity = .24f;
        scene.ApplyPostProcessProfile(grade);
        scene.Sky.IblIntensity = .43f;
        scene.ScreenSpaceOutlineStrength = .46f;
        scene.ScreenSpaceOutlineColor = new(.022f, .01f, .043f);
        scene.SunLight.Direction = Vector3.Normalize(new(-.55f, -1, -.56f));
        scene.SunLight.Color = new(1, .86f, .78f);
        scene.SunLight.Intensity = 1.7f;
        scene.SunLight.CastsShadows = true;
        scene.PointLightCount = 4;
    }

    public void Draw(Shift game, float dt)
    {
        t = game.Time;
        bool title = game.Scene == Act.Title;
        close = title ? 1 : game.Playing ? 0 : Max(0, close - dt * 2.8f);
        float blend = close * close * (3 - 2 * close);
        Vector3 shake = new Vector3(Sin(t * 178), Cos(t * 153), 0) * game.Shake * .53f;
        scene.Camera.Position = Vector3.Lerp(new(0, 16.6f, 19.5f), new(-1.55f, 3.7f, 9), blend) + shake;
        scene.Camera.Target = Vector3.Lerp(new(0, .55f, .35f), new(-1.54f, 1.2f, 1.7f), blend) + shake;
        scene.Camera.FovYRadians = .493f;
        scene.PointLights[0] = new PointLight
        {
            Position = At(game.Pip, 1.4f),
            Color = game.Power ? new(1, .45f, .15f) : new(.1f, .95f, .9f),
            Intensity = game.Flight > 0 ? 5 : 2,
            Range = 4
        };
        scene.PointLights[1] = new PointLight
        {
            Position = new(0, 5, -4),
            Color = game.Scene == Act.Midnight ? new(1, .04f, .1f) : new(.44f, .28f, 1),
            Intensity = 14,
            Range = 12
        };
        for (int s = -1; s <= 1; s += 2)
        {
            scene.PointLights[s < 0 ? 2 : 3] = new PointLight
            {
                Position = new(8 * s, 3, -4),
                Color = new(1, .46f, .2f),
                Intensity = 10 + Sin(t * 4),
                Range = 8
            };
        }

        Lobby(game);
        if (!title)
        {
            Cast(game);
        }

        Page(game);
        Partner(game);
        Effects(game);
        shop.Finish(t);
    }

    void Part(Form form, Dye dye, float x, float y, float z, float w, float h, float d,
        float roll = 0, float pitch = 0, float yaw = 0)
    {
        var m = CreateScale(w, h, d);
        if (roll != 0 || pitch != 0 || yaw != 0)
        {
            m *= CreateFromYawPitchRoll(yaw, pitch, roll);
        }

        shop.Draw(form, dye, m * CreateTranslation(x, y, z) * root);
    }

    void Orb(Dye color, float x, float y, float z, float size) => Part(Puff, color, x, y, z, size, size, size);

    void Lobby(Shift game)
    {
        root = Matrix4x4.Identity;
        Part(Block, Ink, 0, -1.5f, 0, 36, .45f, 24);
        Part(Block, Wine, 0, -.55f, 0, 9.7f, .44f, 5.5f);
        Part(Block, Gold, 0, -.22f, 0, 9.6f, .13f, 5.45f);
        Part(Block, Night, 0, -.09f, 0, 9.23f, .08f, 5.14f);
        for (int x = -5; x <= 5; x++)
        {
            for (int z = -2; z <= 2; z++)
            {
                Part(Block, (x + z) % 2 == 0 ? Jade : Lagoon, x * 1.63f, -.045f, z * 1.85f, .814f, .045f, .924f);
            }
        }

        Part(Block, Gold, 0, .004f, 0, 2.19f, .003f, 4.7f);
        Part(Block, Wine, 0, .009f, 0, 2.12f, .003f, 4.71f);
        Part(Block, Velvet, 0, .014f, 0, 1.87f, .003f, 4.72f);
        Part(Halo, Gold, 0, .025f, 0, 1.74f, .052f, 1.74f);
        for (int i = 0; i < 8; i++)
        {
            Part(Block, Wine, 0, .021f, 0, .115f, .003f, 1.36f, yaw: PI / 8 * i);
        }

        for (int i = -9; i <= 9; ++i)
        {
            bool pressed = game.Ivories == i + 9;
            Part(Block, pressed ? Lamp : Cream, i, pressed ? -.06f : -.016f, 5.04f, .476f, .045f, .36f);
            if ((i + 14) % 7 is not (0 or 3))
            {
                Part(Block, Ink, i - .5f, .04f, 4.91f, .23f, .05f, .23f);
            }
        }
        for (int s = -1; s <= 1; s += 2)
        {
            Part(Block, Gold, 9.15f * s, .12f, 0, .1f, .18f, 4.84f);
            for (int i = -4; i <= 4; i++)
            {
                Orb(Lamp, s * 9.15f, .34f, i, .09f);
            }
        }
        Part(Block, Gold, 0, .12f, -4.87f, 9.2f, .18f, .12f);
        Part(Block, Night, 0, 3.4f, -7.3f, 34, 6.5f, .3f);
        for (int i = -12; i <= 12; ++i)
        {
            float top = 4 + 1.1f * Cos(i * 1.4f);
            Part(Block, i % 2 == 0 ? Plum : Ink, i * 1.33f, top / 2 - .6f, -6.8f, .65f, top / 2 + .6f, .25f);
            Part(Pin, Night, i * 1.33f, top + .53f, -6.8f, .9f, .65f, .72f);
            for (int j = 0; j < 2; j++)
            {
                Part(Block, (i + j) % 3 == 0 ? Mint : Gold, i * 1.33f + .37f * (2 * j - 1), .74f + j * .65f,
                    -6.52f, .12f, .19f, .05f);
            }

            for (int j = 0; j < 3; j++)
            {
                Part(Block, j == 1 && i % 3 == 0 ? Mint : Lamp, i * 1.33f + .29f * (j - 1), top - .7f, -6.52f, .065f, .25f, .05f);
            }

            Orb(Snow, i * 1.18f, 5.85f + Sin(i * 7 + t * .4f), -6.8f, .06f);
        }
        // A suspended pocket watch is the hotel sign. Its hands keep impossible time.
        root = CreateTranslation(0, 3.35f, -6.04f);
        Dial(1.92f, t * .26f, false);
        root = Matrix4x4.Identity;
        for (int s = -1; s <= 1; s += 2)
        {
            for (int i = 0; i < 9; i++)
            {
                float x = s * (9.8f + .66f * i);
                Part(Tin, i % 2 == 0 ? Wine : Velvet, x, 3.2f, -5.05f, .58f, 5, .54f);
                Part(Tin, i % 2 == 0 ? Wine : Plum, s * 11.87f, .22f, -4.8f + i * 1.22f, .95f, 1.7f, .97f);
            }
            Part(Tin, Gold, s * 9.49f, 2.6f, -5, .275f, 3.6f, .275f);
            Orb(Lamp, s * 9.49f, 5.72f, -5, .52f);
            for (int i = 0; i < 15; i++)
            {
                float x = 2.1f + .49f * i;
                float y = 5.55f - 1.2f * Sin(PI * i / 14);
                Orb(i % 3 == 0 ? Mint : Lamp, s * x, y, -5.2f, .11f);
            }
        }
        if (game.Scene is Act.Title or Act.Letter)
        {
            return;
        }

        for (int i = 0; i < 3; i++)
        {
            if (game.Scene == Act.Wake && game.Targets[i].Life > 0)
            {
                continue;
            }

            root = CreateTranslation(At(Desks[i] with { Y = -5.52f }, .83f + .14f * Sin(t * 3 + i)));
            Part(Puff, guests[i], 0, 0, 0, .5f, .57f, .46f);
            puppet.Face(t, .48f, .08f, .4f, game.Scene == Act.Encore);
            for (int s = -1; s <= 1; s += 2)
            {
                Part(Puff, Cream, s * .53f, .22f * Cos(t * 6 + i), 0, .16f, .2f, .13f);
            }

            if (i == 0)
            {
                Part(Tin, Velvet, 0, .45f, 0, .7f, .09f, .62f);
            }

            if (i == 1)
            {
                Orb(Gold, 0, .54f, 0, .15f);
            }

            if (i == 2)
            {
                Part(Tin, Ink, 0, .56f, 0, .32f, .23f, .33f);
            }

            if (game.Read[i] || !game.Playing)
            {
                continue;
            }

            root = CreateTranslation(At(Mail[i], .035f));
            Part(Halo, Mint, 0, 0, 0, .67f, .2f, .67f);
            root = CreateRotationX(-.43f) * CreateRotationY(.42f * Sin(t * 2)) *
                CreateTranslation(At(Mail[i], 1.72f + .16f * Sin(t * 3 + i)));
            Part(Block, Cream, 0, 0, 0, .41f, .25f, .055f);
            for (int s = -1; s <= 1; s += 2)
            {
                Part(Block, Wine, .186f * s, .085f, .065f, .23f, .024f, .02f, s * .58f);
            }

            Orb(Coral, 0, -.04f, .07f, .095f);
        }
    }

    void Dial(float r, float angle, bool angry)
    {
        var save = root;
        root = CreateScale(r) * root;
        Part(Tin, Gold, 0, 0, 0, 1, .17f, 1, pitch: PI / 2);
        Part(Tin, angry ? Cream : Night, 0, 0, .18f, .89f, .03f, .89f, pitch: PI / 2);
        for (int j = 0; j < 12; j++)
        {
            float a = j * PI / 6;
            Part(Block, angry ? Wine : Lamp, .77f * Sin(a), .77f * Cos(a), .225f, .025f, j % 3 == 0 ? .095f : .05f, .023f, -a);
        }
        Part(Block, angry ? Coral : Mint, .32f * Sin(angle), .32f * Cos(angle), .26f, .03f, .35f, .023f, -angle);
        Part(Block, Gold, -.19f, .16f, .26f, .046f, .28f, .02f, .87f);
        Orb(Alarm, 0, 0, .3f, .086f);
        root = save;
    }

    void Page(Shift g)
    {
        root = CreateTranslation(At(g.Player, .04f));
        Part(Puff, Ink, 0, 0, 0, .55f, .012f, .36f);
        float run = Min(1, g.Velocity.Length() / 6), step = Sin(t * 19) * run;
        float tilt = .045f * Sin(t * 3) - .012f * g.Velocity.X;
        float sy = g.Stretch + .024f * Sin(t * 4), wide = 1 / Sqrt(sy);
        root = CreateScale(wide, sy, wide) * CreateRotationZ(tilt) *
            CreateRotationX(-.29f * (1 - close)) * CreateRotationY(.036f * g.Velocity.X - close * .28f) *
            CreateTranslation(At(g.Player, .08f + g.Height + .11f * Abs(step)));
        var coat = g.Grace > 0 && Sin(t * 28) > 0 ? Snow : Coral;
        for (int s = -1; s <= 1; s += 2)
        {
            Part(Puff, Ink, .21f * s, .13f + .12f * Max(0, step * s), .11f + s * step * .21f, .17f, .15f, .26f);
            Part(Puff, Cream, s * .456f, .45f - s * step * .13f, .09f - s * step * .3f, .153f, .17f, .18f);
            float flap = -.31f * s + .09f * Sin(t * 5) - step * .18f;
            Part(Puff, Cream, s * .36f, 1.83f, -.11f, .16f, .61f, .148f, flap);
            Part(Puff, Blush, s * .36f, 1.86f, -.006f, .09f, .47f, .064f, flap);
        }
        Part(Bell, coat, 0, .54f, 0, .42f, .39f, .38f);
        Part(Tin, Gold, 0, .285f, 0, .414f, .038f, .388f);
        Orb(Lamp, 0, .51f, .36f, .06f);
        Part(Puff, Cream, 0, 1.15f, 0, .606f, .544f, .556f);
        puppet.Face(t, .6f, 1.18f, .503f, g.Scene is Act.Title or Act.Encore || g.Height > 0);
        Part(Tin, coat, 0, 1.68f, .136f, .32f, .176f, .316f, -.12f);
        Part(Tin, Gold, 0, 1.84f, .136f, .337f, .04f, .338f, -.12f);
        Part(Puff, Ink, 0, 1.545f, .36f, .34f, .047f, .28f);
        Orb(Lamp, 0, 1.69f, .445f, .084f);
        for (int s = -1; s <= 1; s += 2)
        {
            Part(Puff, Mint, .112f * s, .74f, .39f, .138f, .09f, .084f, .35f * s);
        }

        Orb(Gold, 0, .74f, .46f, .054f);
    }

    void Partner(Shift g)
    {
        bool free = g.Flight > 0;
        Dye skin = g.Power ? Lamp : Spirit;
        float h = free ? .91f + .19f * Sin(g.Flight * 9) : 1.29f + g.Height + .14f * Sin(t * 4);
        root = CreateTranslation(At(g.Pip, .039f));
        Part(Puff, Ink, 0, 0, 0, .28f, .014f, .22f);
        if (free)
        {
            for (int j = 1; j <= 6; j++)
            {
                var p = g.Pip - g.Trail * (.27f * j);
                if (Abs(p.X) > Edge + .45f || Abs(p.Y) > Rail + .45f)
                {
                    break;
                }

                shop.Draw(Puff, g.Power ? Lamp : Mint, CreateScale(.027f * (7 - j)) * CreateTranslation(At(p, h)));
            }
        }
        if (g.Playing && !free)
        {
            for (int j = 1; j <= 4; ++j)
            {
                var v = g.Aim * (j * .53f + .36f) + g.Player;
                if (Abs(v.X) < Edge && Abs(v.Y) < Rail)
                {
                    shop.Draw(Puff, g.Catch > 0 ? Lamp : Mint, CreateScale(.07f) * CreateTranslation(At(v, .14f)));
                }
            }
        }

        root = CreateRotationZ(Sin(t * 4) * .18f) * CreateRotationX(-.43f) *
            CreateTranslation(At(g.Pip, h) + new Vector3(.29f, .19f, 0) * close);
        puppet.Pip(t, skin, free);
        if (g.Catch > 0)
        {
            Part(Halo, Lamp, 0, 0, 0, .67f, .65f, .67f);
        }
    }

    void Cast(Shift g)
    {
        if (g.Locked)
        {
            root = CreateTranslation(At(g.Key, .085f));
            Part(Block, Ink, 0, 0, 0, 1.02f, .05f, 1.02f);
            for (int j = -1; j <= 1; j++)
            {
                Part(Block, Mint, .64f * j, .062f, 0, .295f, .048f, .956f);
            }

            for (int s = -1; s <= 1; s += 2)
            {
                Part(Block, Ink, .32f * s, .134f, -.48f, .14f, .045f, .48f);
            }

            float pulse = 1.27f + .13f * Sin(t * 8);
            Part(Halo, Lamp, 0, .15f, 0, pulse, .75f, pulse);
            float y = 1.22f + .2f * Sin(t * 5);
            Part(Pin, Lamp, 0, y, 0, .36f, .27f, .36f, PI);
            Part(Tin, Lamp, 0, y + .43f, 0, .137f, .26f, .137f);
        }
        for (int i = 0; i < g.Targets.Length; ++i)
        {
            var a = g.Targets[i];
            if (a.Life <= 0)
            {
                continue;
            }

            root = CreateTranslation(At(a.Position, .05f));
            bool boss = g.Scene is Act.Midnight or Act.Lost && g.Targets.Length == 1;
            bool bell = g.Scene is Act.Wake or Act.Letter;
            bool windup = !bell && a.Timer < .48f;
            float r = boss ? 1.31f : .76f;
            Part(Puff, Ink, 0, 0, 0, r, .012f, r * .71f);
            Part(Halo, windup ? Alarm : bell ? Lamp : Coral, 0, .04f, 0, r * 1.33f, .52f, r * 1.33f);
            float squish = a.Flash > 0 ? .82f + .19f * Cos(a.Flash * 25) : 1;
            root = CreateScale(r, r * squish, r) * CreateRotationX(-.38f) *
                CreateTranslation(At(a.Position, r * (bell ? .84f : 1.38f + Sin(t * 5 + i) * .13f)));
            Dye metal = a.Flash > .13f ? Snow : windup ? Alarm : Gold;
            if (bell)
            {
                Part(Bell, metal, 0, 0, 0, .84f, .58f, .84f);
                Part(Tin, Wine, 0, -.61f, 0, .97f, .14f, .97f);
                Part(Tin, Coral, 0, .63f, 0, .38f, .09f, .38f);
                for (int j = 0; j < a.Life; j++)
                {
                    Orb(Snow, (j - .5f * (a.Life - 1)) * .35f, 1.07f + .09f * Sin(t * 4), 0, .122f);
                }

                continue;
            }
            Part(Puff, metal, 0, 0, -.1f, 1.06f, 1.08f, .66f);
            Dial(1, t * (windup ? 14 : 2), true);
            for (int s = -1; s <= 1; s += 2)
            {
                Part(Bell, boss ? Wine : Coral, s * .72f, .91f, 0, .42f, .27f, .38f, -.55f * s);
                Part(Block, Ink, s * .32f, .2f, .56f, .23f, .072f, .063f, s * .47f);
                Orb(Ink, s * .3f, .045f, .56f, .104f);
                Part(Puff, Ink, s * .535f, -.91f, .04f, .23f, .27f, .24f);
                if (boss)
                {
                    Part(Puff, Wine, s * .27f, -.26f, .62f, .34f, .126f, .095f, s * .25f);
                }
            }
            if (boss)
            {
                if (g.Locked)
                {
                    for (int j = 0; j < 3; j++)
                    {
                        Part(Halo, Mint, 0, 0, 0, 1.48f, 1, 1.48f, t + j * PI / 3, .45f);
                    }
                }
                Part(Tin, Ink, 0, 1.13f, 0, .69f, .1f, .67f);
                Part(Tin, Ink, 0, 1.45f, 0, .5f, .36f, .5f);
                Part(Tin, Gold, 0, 1.31f, 0, .51f, .055f, .51f);
            }
        }
    }

    void Effects(Shift g)
    {
        root = Matrix4x4.Identity;
        if (g.Dash > 0)
        {
            var direction = Vector2.Normalize(g.Velocity);
            var normal = new Vector2(-direction.Y, direction.X);
            for (int i = -1; i <= 1; i++)
            {
                var p = g.Player - direction * .88f + normal * i * .28f;
                Part(Block, i == 0 ? Lamp : Mint, p.X, g.Height + .5f, p.Y, .035f, .027f, i == 0 ? .86f : .54f,
                    yaw: Atan2(direction.X, direction.Y));
            }
        }
        foreach (var hit in g.Ticks)
        {
            var p = hit.Position;
            Orb(Alarm, p.X, .46f, p.Y, .248f);
            Orb(Snow, p.X, .61f, p.Y + .13f, .097f);
            Part(Puff, Ink, p.X, .047f, p.Y, .25f, .01f, .22f);
        }
        if (g.Wave > 0)
        {
            int count = (int)(Tau * g.Wave / .29f) + 4;
            for (int j = 0; j < count; ++j)
            {
                var (s, c) = SinCos(Tau * j / count);
                var p = g.WaveCenter + g.Wave * new Vector2(s, c);
                if (Abs(p.X) > Edge + .5f || Abs(p.Y) > Rail + .5f)
                {
                    continue;
                }

                Orb(Alarm, p.X, .14f, p.Y, .166f);
            }
        }
        foreach (var b in g.Bits)
        {
            var p = b.Start + b.Velocity * b.Age - Vector3.UnitY * (11 * b.Age * b.Age);
            if (p.Y < .05f)
            {
                continue;
            }

            Part(Block, paper[b.Color], p.X, p.Y, p.Z, .042f, .109f, .024f, b.Age * 14, b.Color + t * 7);
        }
    }
}
