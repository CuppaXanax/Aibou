using System.Diagnostics;
using System.Numerics;
using Aibou.Core.Math;
using Aibou.Drawing;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Aibou.Rhi;
using Aibou.Surfaces;

namespace Aibou.Playground;

readonly record struct Layout(uint Width, uint Height)
{
    public float Scale => MathF.Max(.01f, MathF.Min(Width / 1280f, Height / 720f));
    public Vector2 Size => new(Width / Scale, Height / Scale);
    public Vector2 Origin => Size / 2 - new Vector2(540, 270);
    public Vector2 ToCatalog(Vector2 pixels) => pixels / Scale - Origin;
}

sealed class Hud : IDisposable
{
    static readonly Color4 Carbon = new(.042f, .057f, .072f, .97f), Steel = new(.12f, .16f, .19f),
        Line = new(.26f, .32f, .37f), Text = new(.93f, .96f, .98f), Muted = new(.63f, .71f, .77f),
        Cyan = new(.13f, .9f, .97f), Amber = new(1, .68f, .16f);
    readonly UiOverlayPass ui;
    readonly SurfaceGpuUploader upload;
    readonly RhiTextureHandle board;
    readonly Stopwatch time = Stopwatch.StartNew();
    readonly bool[] missing = Item.Catalog.Select(toy => toy is IRagdollSpawner { Avatar: not Avatar.Mannequin } doll &&
        !Avatars.Available(doll.Avatar)).ToArray();
    int frames, fps;
    public const int Columns = 5;
    public static int Count => Item.Catalog.Length + Workshop.Modes.Length;

    static int RowHeight => 220 / ((Item.Catalog.Length + Columns - 1) / Columns);
    static int Height(int i) => i < Item.Catalog.Length ? RowHeight - 12 : 98;
    static Vector2 Cell(int i) => i < Item.Catalog.Length
        ? new(24 + i % Columns * 208, 109 + i / Columns * RowHeight)
        : new(24 + (i - Item.Catalog.Length) * 208, 363);

    public static int HitTest(Vector2 point)
    {
        for (int i = 0; i < Count; ++i)
        {
            var local = point - Cell(i);
            if (local.X is >= 0 and < 198 && local.Y >= 0 && local.Y < Height(i))
            {
                return i;
            }
        }
        return -1;
    }

    public Hud(UiOverlayPass overlay, IRhiDevice device, IDrawingSurfaceFactory factory)
    {
        ui = overlay;
        upload = new(device);
        using var surface = factory.CreateSurface(new SurfaceId(1), "Fabrication terminal", 1080, 540);
        surface.Render(c =>
        {
            var dark = DrawingBrush.Solid(new(.045f, .065f, .084f));
            var cyan = DrawingBrush.Solid(new(.13f, .9f, .97f));
            var amber = DrawingBrush.Solid(new(1, .68f, .16f));
            var trim = DrawingBrush.Solid(new(.25f, .3f, .35f));
            var white = DrawingBrush.Solid(new(.93f, .96f, .98f));
            void Plate(float x, float y, float w, float h, DrawingBrush brush) =>
                c.FillRoundedRect(new(new(x, y, w, h), 0, 0), brush);
            Plate(0, 0, 1080, 540, trim);
            Plate(1, 1, 1078, 538, dark);
            Plate(1, 1, 1078, 63, DrawingBrush.LinearGradient(new(0, 0), new(1080, 0),
                [new(0, new(.17f, .22f, .25f)), new(1, new(.075f, .09f, .1f))]));
            Plate(1, 64, 1078, 1, cyan);
            Plate(24, 16, 5, 32, amber);
            var title = new BasicDrawingTextShaper().Shape("FABRICATION", new(new VectorBuiltinFontFace(), 32, DrawingColor.White)
            { LetterSpacing = 2 });
            c.DrawGlyphRun(title, new(45, 46), white);
            for (int i = 0; i < 16; ++i)
            {
                int x = 888 + i * 10;
                c.FillPath(new DrawingPathBuilder().MoveTo(new(x, 42)).LineTo(new(x + 8, 24))
                    .LineTo(new(x + 13, 24)).LineTo(new(x + 5, 42)).Close().Build(), i < 6 ? amber : trim);
            }
            for (int i = 0; i < Count; ++i)
            {
                var p = Cell(i);
                int h = Height(i);
                Plate(p.X, p.Y, 198, h, trim);
                Plate(p.X + 1, p.Y + 1, 196, h - 2, DrawingBrush.Solid(new(.095f, .122f, .15f)));
                Plate(p.X + 1, p.Y + 1, 4, h - 2, i < Item.Catalog.Length ? cyan : amber);
                for (int k = 0; k < 3; k++)
                {
                    Plate(p.X + 165 + k * 7, p.Y + 15, 3, 7, trim);
                }
            }
            Plate(24, 483, 1030, 1, trim);
        });
        board = upload.Sync(surface);
    }

    public void Dispose() => upload.Dispose();
    void Box(Vector2 p, float w, float h, Color4 color) => ui.DrawRect(Vector2.Round(p), new(w, h), color);
    void Label(Vector2 p, string label, Color4 color, float scale = 1.5f) =>
        ui.DrawText(Vector2.Round(p), label, color, scale);

    void Menu(Layout layout, Controls controls)
    {
        Box(Vector2.Zero, layout.Size.X, layout.Size.Y, new(.01f, .018f, .025f, .6f));
        var origin = Vector2.Round(layout.Origin);
        ui.DrawTexturedRect(origin, new(1080, 540), board, Color4.White);
        Label(origin + new Vector2(424, 26), "AOBA // SANDBOX     REV 02", Muted);
        Label(origin + new Vector2(24, 81), "01  /  SPAWN     PROPS + ARTICULATED BODIES", Cyan);
        Label(origin + new Vector2(24, 336), "02  /  EQUIP     TOOL MODES", Amber);
        for (int i = 0; i < Count; i++)
        {
            var p = origin + Cell(i);
            int h = Height(i);
            bool toy = i < Item.Catalog.Length, selected = controls.Choice == i;
            var accent = toy ? Cyan : Amber;
            if (selected)
            {
                Box(p, 198, h, accent);
                Box(p + new Vector2(5, 1), 192, h - 2, Steel);
            }
            string name = toy ? Item.Catalog[i].Name : Workshop.Modes[i - Item.Catalog.Length];
            string type = !toy ? "BUILD" : missing[i] ? "FALLBACK" :
                Item.Catalog[i] is IRagdollSpawner doll ? doll.Avatar == Avatar.Mannequin ? "DUMMY" : "VRM" : "RIGID";
            Label(p + new Vector2(16, 14), $"{i + 1:00} / {type}", selected ? accent : Muted);
            Label(p + new Vector2(16, h >= 90 ? 43 : 32), name, Text, name.Length <= 10 ? 2 : 1.5f);
            if (h >= 90)
            {
                string info = toy ? Item.Catalog[i].Bodies == 1 ? "01 BODY" : $"{Item.Catalog[i].Bodies:00} BODIES" : "TOOL 04";
                Label(p + new Vector2(16, 73), selected ? "> SELECT" : info, accent);
            }
        }
        Label(origin + new Vector2(24, 504), controls.Pad ? "DPAD NAVIGATE     A CONFIRM     B CLOSE" : "CLICK SELECT     Q CLOSE", Text);
        Label(origin + new Vector2(831, 504), "SIMULATION PAUSED", Amber);
    }

    public void Draw(Playground game, Controls controls, bool sync, uint width, uint height, bool overview)
    {
        frames++;
        if (time.Elapsed.TotalSeconds >= .45)
        {
            fps = (int)Math.Round(frames / time.Elapsed.TotalSeconds);
            time.Restart();
            frames = 0;
        }
        var layout = new Layout(width, height);
        ui.DpiScale = layout.Scale;
        var size = layout.Size;
        float px = 1 / layout.Scale;
        Box(new(20, 20), 253, 44, Carbon);
        Box(new(20, 20), 4, 44, Amber);
        Label(new(36, 36), "AOBA / COURT   02", Text);
        string stats = $"{game.Props.Count:00} PROP   {game.Props.Count(p => p.Item is IRagdollSpawner):00} RIG   " +
            $"{(fps > 0 ? fps.ToString() : "---")} FPS   F4 {(sync ? "SYNC" : "FREE")}";
        float w = stats.Length * 12 + 30;
        Box(new(size.X - w - 20, 20), w, 44, Carbon);
        Box(new(size.X - w - 20, 20), w, px, Cyan);
        Label(new(size.X - w - 5, 36), stats, Cyan);
        if (overview)
        {
            return;
        }

        if (game.Menu)
        {
            Menu(layout, controls);
            return;
        }
        var corner = new Vector2(20, size.Y - 120);
        Box(corner, 340, 100, Carbon);
        Box(corner, 340, px, Cyan);
        for (int i = 0; i < Tool.Belt.Length; i++)
        {
            int stride = 315 / Tool.Belt.Length;
            var pos = corner + new Vector2(14 + i * stride, 13);
            bool selected = Tool.Belt[i] == game.Equipped;
            Box(pos, stride - 7, 27, selected ? Amber : Steel);
            Label(pos + new Vector2((stride - 31) / 2, 8), $"{i + 1:00}", selected ? Carbon : Muted);
        }
        Label(corner + new Vector2(15, 59), game.Equipped.Name, Text, 2);
        string mode = game.Equipped == Tool.Builder ? Workshop.Modes[(int)game.Mode] :
            game.Flying ? "NOCLIP" : game.Thrust ? "JETS ON" : "ON FOOT";
        Label(corner + new Vector2(326 - mode.Length * 12, 62), mode, Amber);
        var help = new Vector2(372, size.Y - 88);
        Box(help, 437, 68, Carbon);
        Box(help, 437, px, Line);
        Label(help + new Vector2(16, 13), game.Equipped.Hint(controls.Pad, game.Held != null), Cyan);
        Label(help + new Vector2(16, 41), controls.Pad ? "START MENU  Y FLY  DOWN UNDO" : "Q MENU  V FLY  Z UNDO  C CLEAN", Text);
        var center = size / 2;
        if (game.ToastTime > 0 || game.OnLift)
        {
            string text = game.OnLift ? controls.Pad ? "RS / LIFT" : "E / NEXT FLOOR" : game.Toast;
            Box(center + new Vector2(-16 - text.Length * 8, 130), 32 + text.Length * 16, 38, Carbon);
            Label(center + new Vector2(-text.Length * 8, 141), text, Amber, 2);
        }
        Box(center - new Vector2(3), 6, 6, Carbon);
        Box(center - Vector2.One, 2, 2, Text);
        for (int s = -1; s <= 1; s += 2)
        {
            Box(center + new Vector2(-4 + s * 13, -1), 8, 2, Cyan);
            Box(center + new Vector2(-1, -4 + s * 13), 2, 8, Cyan);
        }
    }
}
