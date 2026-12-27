using System.Numerics;
using Aibou.Core.Math;
using Aibou.Drawing;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Aibou.RHI;
using Aibou.Surfaces;
using static System.MathF;

namespace Bellhop;

sealed class Playbill : IDisposable
{
    static readonly Color4 Ink = new(.064f, .046f, .15f), Milk = new(1, .956f, .81f),
        Coral = new(1, .22f, .36f), Honey = new(1, .76f, .24f), Aqua = new(.34f, 1, .86f);
    readonly UiOverlayPass ui;
    readonly SurfaceGpuUploader upload;
    readonly RHITextureHandle sign, heart, badge;
    bool pad;

    public Playbill(UiOverlayPass ui, IRHIDevice device, IDrawingSurfaceFactory surfaces)
    {
        this.ui = ui;
        upload = new(device);
        using var logo = surfaces.CreateSurface(new SurfaceId(1), "Marquee", 640, 242);
        using var life = surfaces.CreateSurface(new SurfaceId(2), "Life", 48, 48);
        using var face = surfaces.CreateSurface(new SurfaceId(3), "Pip", 96, 96);
        var pink = DrawingBrush.Solid(new(1, .18f, .32f));
        var gold = DrawingBrush.Solid(new(1, .78f, .28f));
        var navy = DrawingBrush.Solid(new(.064f, .046f, .15f));
        var white = DrawingBrush.Solid(new(1, .95f, .82f));
        var sea = DrawingBrush.Solid(new(.3f, 1f, .88f));
        logo.Render(c =>
        {
            c.FillRoundedRect(new(new(2, 2, 636, 238), 70, 70), navy);
            c.FillRoundedRect(new(new(8, 8, 624, 226), 64, 64), gold);
            c.FillRoundedRect(new(new(14, 14, 612, 214), 58, 58), DrawingBrush.LinearGradient(new(0, 0), new(0, 222),
                [new(0, new(.54f, .05f, .25f)), new(1, new(.1f, .04f, .17f))]));
            for (int i = 0; i < 17; ++i)
            {
                c.FillEllipse(new(new(64 + i * 32, 30), 5, 5), i % 2 == 0 ? white : gold);
                c.FillEllipse(new(new(64 + i * 32, 212), 5, 5), i % 2 == 0 ? gold : white);
            }
            VectorBuiltinFontFace font = new();
            BasicDrawingTextShaper shaper = new();
            var title = shaper.Shape("BELLHOP!", new(font, 112, DrawingColor.White) { LetterSpacing = 1 });
            c.DrawGlyphRun(title, new(40, 154), navy);
            c.DrawGlyphRun(title, new(40, 147), pink);
            c.DrawGlyphRun(title, new(40, 140), white);
            c.DrawGlyphRun(title, new(43, 140), white);
            var sub = shaper.Shape("THE LAST WAKE-UP CALL", new(font, 26, DrawingColor.White) { LetterSpacing = 3 });
            c.DrawGlyphRun(sub, new(121, 188), gold);
        });
        life.Render(c =>
        {
            c.FillPath(new DrawingPathBuilder().MoveTo(new(24, 44))
                .CubicTo(new(-22, 12), new(15, -8), new(24, 12))
                .CubicTo(new(33, -8), new(70, 12), new(24, 44)).Close().Build(), DrawingBrush.Solid(DrawingColor.White));
        });
        face.Render(c =>
        {
            c.FillEllipse(new(new(48, 48), 47, 47), gold);
            c.FillEllipse(new(new(48, 48), 43, 43), navy);
            c.FillEllipse(new(new(48, 21), 7, 7), gold);
            c.FillEllipse(new(new(48, 71), 9, 9), pink);
            c.FillPath(new DrawingPathBuilder().MoveTo(new(13, 67)).LineTo(new(22, 45))
                .CubicTo(new(24, 12), new(72, 12), new(74, 45)).LineTo(new(83, 67)).Close().Build(), sea);
            c.FillRoundedRect(new(new(13, 64, 70, 7), 3, 3), gold);
            c.FillEllipse(new(new(38, 46), 4, 7), navy);
            c.FillEllipse(new(new(58, 46), 4, 7), navy);
        });
        sign = upload.Sync(logo);
        heart = upload.Sync(life);
        badge = upload.Sync(face);
    }

    public void Dispose() => upload.Dispose();
    void Box(float x, float y, float w, float h, Color4 c) => ui.DrawRect(new(x, y), new(w, h), c);
    void Text(float x, float y, string label, float scale, Color4 color) =>
        ui.DrawText(new(Round(x), Round(y)), label, color, scale);
    void Center(float y, string label, float scale, Color4 color, float x = 640) =>
        Text(x - label.Length * 4 * scale, y, label, scale, color);
    string Keys(string keyboard, string controller) => pad ? controller : keyboard;

    void Ticket(float x, float y, float w, float h, Color4 border)
    {
        Box(x + 5, y + 7, w, h, new(0, 0, .04f, .52f));
        Box(x, y, w, h, border);
        Box(x + 3, y + 3, w - 6, h - 6, Ink);
        for (int s = 0; s < 2; s++)
        {
            Box(x + 10 + s * (w - 26), y + 10, 6, 6, border);
            Box(x + 10 + s * (w - 26), y + h - 16, 6, 6, border);
        }
    }

    public void Draw(Shift g, bool controller, uint width)
    {
        pad = controller;
        ui.DpiScale = width / 1280f;
        float pulse = Sin(g.Time * 4);
        if (g.Scene == Act.Title)
        {
            Box(0, 0, 1280, 52, Ink);
            Box(0, 49, 1280, 3, Honey);
            Center(18, "HOTEL HUSH     *     ONE NIGHT ONLY     *     11:59 PM", 2, Honey);
            ui.DrawTexturedRect(new(28, 153 + 6 * pulse), new(640, 242), sign, Color4.White);
            Ticket(89, 430, 520, 106, Honey);
            Center(451, "A PINBALL GHOST STORY", 2, Aqua, 349);
            Center(492 + 2 * pulse, Keys("ENTER  /  CHECK IN", "A  /  CHECK IN"), 3, Milk, 349);
            Box(0, 660, 1280, 60, Ink);
            Center(683, Keys("WASD MOVE    MOUSE AIM    LMB TOSS    SPACE HOP    RMB DASH    M SOUND",
                "LS MOVE    RS AIM    X / RT TOSS    A HOP    B DASH    START PAUSE"), 2, Milk);
            return;
        }
        if (g.Playing && !g.Paused)
        {
            Ticket(18, 16, 308, 93, Honey);
            for (int i = 0; i < g.MaxHeart; ++i)
            {
                ui.DrawTexturedRect(new(42 + i * 37, 26), new(34, 34), heart, i < g.Heart ? Coral : new(.32f, .24f, .43f));
            }

            Text(43, 74, $"MAIL {g.Post}/3", 2, Aqua);
            Text(200, 74, "DASH", 2, Milk);
            Box(271, 74, 27 * Math.Clamp(1 - g.Cooldown / .72f, 0, 1), 13, g.Cooldown > 0 ? Coral : Aqua);
            Ticket(953, 16, 309, 93, Honey);
            Text(980, 32, "TIPS", 2, Honey);
            Text(1068, 31, $"{g.Score:000000}", 3, Milk);
            Text(980, 74, $"CHAIN x{g.Chain:00}", 2, Coral);
            Text(1154, 74, $"HI {g.Best:00}", 2, Aqua);
            Box(354, 16, 572, 58, Ink);
            string objective = g.Scene switch
            {
                Act.Wake => $"I  /  RING ALL BELLS    {g.Targets.Count(a => a.Life == 0)}/3",
                Act.Alarms => $"II  /  SILENCE ALARMS   {g.Targets.Count(a => a.Life == 0)}/3",
                _ when g.Locked => $"LAND ON KEYS    {g.Note % 3}/3",
                _ => g.WaveTime < .78f ? "JUMP!   CHIME INCOMING" : "III  /  SIR TEN O'CLOCK"
            };
            Center(32, objective, 2.5f, g.WaveTime < .78f ? Coral : Milk);
            if (g.Scene == Act.Midnight)
            {
                for (int i = 0; i < Shift.ClockLife; ++i)
                {
                    Box(364 + i * 23, 60, (i + 1) % 8 == 0 ? 16 : 21, 9,
                        g.Targets[0].Life > i ? g.Locked ? Aqua : Coral : new(.27f, .16f, .32f));
                }
            }
            if (g.Pop > 0)
            {
                float y = 145 - 55 * (.55f - g.Pop);
                Center(y + 4, g.Punch, 4, Ink, 643);
                Center(y, g.Punch, 4, Honey);
            }
            if (g.Grace > .99f && g.Heart < g.MaxHeart)
            {
                Box(0, 0, 1280, 720, new(1, .02f, .15f, .12f));
            }

            string tip = g.Scene switch
            {
                Act.Wake => "Hop through floating mail. Bank off a rail for bonus damage!",
                Act.Alarms => "Dash through sparks. Tap toss on the gold catch for power!",
                _ when g.Locked => "Jump and land on the glowing piano tile to break his lock!",
                _ => "Jump the chime. My flight clears sparks, even coming back!"
            };
            Ticket(63, 613, 1154, 88, Aqua);
            ui.DrawTexturedRect(new(84, 620), new(72, 72), badge, Color4.White);
            Text(169, 631, g.MessageTime > 0 ? g.Message : tip, 2, Milk);
            Text(169, 666, Keys("WASD MOVE   LMB TOSS / RECALL   SPACE HOP   RMB DASH   P PAUSE",
                "LS MOVE    X TOSS / RECALL    A HOP    B DASH    START PAUSE"), 1.75f, Honey);
            return;
        }
        Box(0, 0, 1280, 720, new(.04f, .01f, .14f, .58f));
        float slide = g.Paused ? 0 : 166 * Pow(Max(0, 1 - g.Age * 4), 3);
        float y0 = 176 + slide;
        Ticket(108, y0, 1064, 368, Honey);
        ui.DrawTexturedRect(new(592, y0 - 62 + pulse * 3), new(96, 96), badge, Color4.White);
        string title, a, b, c, go = Keys("ENTER  /  CONTINUE", "A  /  CONTINUE");
        if (g.Paused)
        {
            title = "ROOM SERVICE";
            a = Keys("WASD move  /  Mouse aim  /  Hold left click to throw",
                "Left stick move  /  Right stick aim  /  Hold X or RT");
            b = "Tap again to recall. Tap on a gold catch for a power toss.";
            c = Keys("J auto-aim   SPACE hop   RMB dash   M sound   R restart",
                "RS neutral auto-aim   A hop   B dash   Y sound   BACK reset");
            go = Keys("P  /  RESUME", "START  /  RESUME");
        }
        else
        {
            switch (g.Scene)
            {
                case Act.Letter:
                    title = g.DoubleTime ? "DOUBLE TIME  /  2X TIPS" : "ONE MINUTE TO NEVER";
                    a = "PAGE: If the clock strikes twelve, our ghosts check out.";
                    b = "PIP: Ring all three bells. Give them time to say goodbye.";
                    c = Keys("Aim + hold LMB to toss Pip. Hold J for auto-aim.",
                        "Hold X for auto-aim. Steer with RS for bank shots.");
                    go = Keys("ENTER  /  START SHIFT", "A  /  START SHIFT");
                    break;
                case Act.Bill:
                    title = "THE BILL, PLEASE";
                    a = "PEEP: I left my wallet in my other life.";
                    b = "PIP: We could comp their rooms. Or charge for eternity.";
                    c = Keys("ENTER: On the house (+2 hearts)", "A: On the house (+2 hearts)");
                    go = Keys("F: Charge double (+1 damage)", "Y: Charge double (+1 damage)");
                    break;
                case Act.Hearing:
                    title = "SIR TEN O'CLOCK";
                    a = g.Free ? "No charge?! I shall audit you into next Tuesday!" :
                        "Charging the dead? Finally, management material.";
                    b = "PAGE: You keep taking minutes. I only want one back.";
                    c = "Break the clock! Jump the pink ring. Dash through sparks.";
                    break;
                case Act.Lost:
                    title = "OUT OF TIME";
                    a = "PIP: We did get one thing back.";
                    b = "PAGE: My job?     PIP: The deposit on the bell.";
                    c = $"Tips {g.Score}    /    Best chain x{g.Best}    /    Mail {g.Post} of 3";
                    go = Keys("ENTER  /  RETRY ACT     R  /  REWIND", "A  /  RETRY ACT    BACK  /  REWIND");
                    break;
                default:
                    title = g.Post == 3 ? "THE FOURTH GUEST" : "ENCORE!";
                    a = g.Free ? "They stayed for one more song. Nobody asked for a receipt." :
                        "The ghosts bought the hotel. You work for a cat now.";
                    b = g.Post == 3 ? "Page plays one wrong note. Behind the wall, Mum sings." :
                        "PIP: Someone left three letters. Same handwriting as you.";
                    c = $"Tips {g.Score}    Chain x{g.Best}    Mail {g.Post}/3    Record {g.Record}";
                    go = Keys("ENTER  /  PLAY AGAIN    F  /  DOUBLE TIME", "A  /  PLAY AGAIN    Y  /  DOUBLE TIME");
                    break;
            }
        }

        Center(y0 + 56, title, 4, Honey);
        Center(y0 + 127, a, 2, Milk);
        Center(y0 + 172, b, 2, Milk);
        Center(y0 + 234, c, 2, Aqua);
        Center(y0 + 302 + pulse, go, 2.5f, Coral);
    }
}
