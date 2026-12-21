using System.Numerics;
using Aibou.Core.Math;
using Aibou.Drawing;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using Aibou.Rhi;
using Aibou.Surfaces;

namespace ClayFace;

sealed class Hud : IDisposable
{
    static readonly Color4 Ink = new(.092f, .069f, .226f), Gold = new(1, .808f, .27f), Mint = new(.39f, 1, .795f);
    readonly UiOverlayPass ui;
    readonly SurfaceGpuUploader uploader;
    readonly RhiTextureHandle hand, pinch;

    public Hud(UiOverlayPass ui, IRhiDevice device, IDrawingSurfaceFactory factory)
    {
        this.ui = ui;
        uploader = new(device);
        hand = Glove(false);
        pinch = Glove(true);

        RhiTextureHandle Glove(bool closed)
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
        ui.DrawText(new(34, 691), "LMB PULL   RMB/SHIFT PIN   R RESET   MMB/ARROWS SPIN   WHEEL TWIST   TAB LOOK   F STOP-MOTION", Gold, 1.5f);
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

    public void Dispose() => uploader.Dispose();
}
