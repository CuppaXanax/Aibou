using System.Numerics;
using Aibou.Core.Math;
using Aibou.Drawing;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Aibou.RHI;
using Aibou.Surfaces;

namespace ClayFace;

sealed class Hud : IDisposable
{
    static readonly Color4 Ink = new(.092f, .069f, .226f), Gold = new(1, .808f, .27f), Mint = new(.39f, 1, .795f);
    static readonly Color4 Orange = new(1, .48f, .15f), Dim = new(.43f, .43f, .52f);
    static readonly string[] LabFeatureLabels = ["MACRO SHAPE", "PRINTS", "VARIABLE ROUGHNESS", "GRAIN", "SPECULAR"];
    readonly UiOverlayPass ui;
    readonly SurfaceGpuUploader uploader;
    readonly RHITextureHandle hand, pinch;

    public Hud(UiOverlayPass ui, IRHIDevice device, IDrawingSurfaceFactory factory)
    {
        this.ui = ui;
        uploader = new(device);
        hand = Glove(false);
        pinch = Glove(true);

        RHITextureHandle Glove(bool closed)
        {
            using var surface = factory.CreateSurface(new SurfaceId(closed ? 2 : 1), "Mitten", 48, 48);
            surface.Render(c =>
            {
                for (int inset = 0; inset <= 3; inset += 3)
                {
                    var brush = DrawingBrush.Solid(inset == 0 ? new(.092f, .069f, .226f)
                        : closed ? new(1, .808f, .27f) : DrawingColor.White);
                    c.FillEllipse(new(new(25, 29), 17 - inset, 16 - inset), brush);
                    c.FillEllipse(new(new(10, 26), 9 - inset, 7 - inset), brush);
                    for (int finger = 0; finger < 4; ++finger)
                    {
                        int y = (closed ? 10 : 1) + Math.Abs(finger - 1) * 3;
                        c.FillRoundedRect(new(new(8 + finger * 8 + inset, y + inset, 12 - 2 * inset, 29 - y), 6, 6), brush);
                    }
                }
            });
            return uploader.Sync(surface);
        }
    }

    public void Draw(Toy toy, Vector2 mouse, int fps, long bytes)
    {
        if (toy.Lab)
        {
            DrawLab(toy);
            return;
        }

        ui.DrawRect(new(22, 22), new(248, 70), Ink);
        ui.DrawRect(new(22, 22), new(6, 70), Gold);
        ui.DrawText(new(42, 34), "SPROUT!", Gold, 3);
        ui.DrawText(new(42, 65), toy.Mode switch { 0 => "NINTENDO TOY", 1 => "CLAY", _ => "JELLY SLIME" }, Mint, 2);
        if (toy.StopMotion)
        {
            ui.DrawText(new(42, 103), "12 FPS / STOP", Color4.White, 2);
        }
        Span<char> line = stackalloc char[64];
        ui.DrawRect(new(984, 22), new(274, 70), Ink);
        "PINS 0/4".AsSpan().CopyTo(line);
        line[5] = (char)('0' + toy.Pinned);
        ui.DrawText(new(1000, 35), line[..8], Mint, 2);
        fps.TryFormat(line, out int n);
        const string label = " FPS  TOY ";
        label.AsSpan().CopyTo(line[n..]);
        n += label.Length;
        bytes.TryFormat(line[n..], out int digits);
        n += digits;
        const string unit = " B/FRAME";
        unit.AsSpan().CopyTo(line[n..]);
        ui.DrawText(new(1000, 66), line[..(n + unit.Length)], Color4.White, 1.5f);
        ui.DrawRect(new(0, 674), new(1280, 46), Ink);
        ui.DrawText(new(34, 691), "LMB PULL   RMB/SHIFT PIN   R RESET   MMB/ARROWS SPIN   WHEEL TWIST   TAB LOOK   F STOP-MOTION   L LAB", Gold, 1.5f);
        if (toy.Hover || toy.Holding)
        {
            ui.DrawTexturedRect(mouse - new Vector2(20, toy.Holding ? 21 : 5), new(42), toy.Holding ? pinch : hand, Color4.White);
        }
        else
        {
            ui.DrawRect(mouse - new Vector2(9, 1), new(18, 2), Mint);
            ui.DrawRect(mouse - new Vector2(1, 9), new(2, 18), Mint);
        }
    }

    void DrawLab(Toy toy)
    {
        ui.DrawRect(new(22, 22), new(254, 104), Ink);
        ui.DrawRect(new(22, 22), new(5, 104), Orange);
        ui.DrawText(new(40, 34), "SPHERE LAB", Orange, 2);
        ui.DrawText(new(40, 64), toy.LabStyle switch
        {
            1 => "A / PROCEDURAL",
            2 => "B / TEXTURE",
            _ => "C / HYBRID"
        }, Color4.White, 1.6f);
        ui.DrawText(new(40, 95), "ORANGE CLAY", Mint, 1.25f);

        ui.DrawRect(new(1004, 22), new(254, 160), Ink);
        ui.DrawText(new(1020, 34), "STUDIO", Mint, 1.6f);
        ui.DrawText(new(1140, 34), toy.LabPaused ? "PAUSED" : "12 FPS",
            toy.LabPaused ? Orange : Color4.White, 1.25f);

        Span<char> line = stackalloc char[48];
        "FRAME ".AsSpan().CopyTo(line);
        toy.LabFrame.TryFormat(line[6..], out int frameDigits);
        ui.DrawText(new(1020, 57), line[..(6 + frameDigits)], Color4.White, 1.4f);
        "ZOOM ".AsSpan().CopyTo(line);
        toy.LabZoom.TryFormat(line[5..], out int zoomDigits, "0.00");
        line[5 + zoomDigits] = 'x';
        ui.DrawText(new(1140, 57), line[..(6 + zoomDigits)], Color4.White, 1.4f);

        for (int i = 0; i < LabFeatureLabels.Length; ++i)
        {
            bool enabled = (toy.LabFeatures & (1 << i)) != 0;
            ui.DrawRect(new(1020, 82 + i * 18), new(8, 8), enabled ? Mint : Dim);
            ui.DrawText(new(1038, 79 + i * 18), LabFeatureLabels[i], enabled ? Color4.White : Dim, 1.15f);
        }

        ui.DrawRect(new(0, 635), new(1280, 85), Ink);
        ui.DrawRect(new(0, 635), new(1280, 2), Orange);
        ui.DrawText(new(32, 650),
            "L CLOSE   A/B/C MODEL   DRAG ORBIT   SHIFT+DRAG KEY LIGHT   WHEEL ZOOM", Gold, 1.5f);
        ui.DrawText(new(32, 682),
            "1 SHAPE   2 PRINTS   3 ROUGHNESS   4 GRAIN   5 SPECULAR   F RUN/PAUSE   . STEP",
            Color4.White, 1.5f);
    }

    public void Dispose() => uploader.Dispose();
}
