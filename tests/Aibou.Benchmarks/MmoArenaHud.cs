using System.Globalization;
using System.Numerics;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.Passes;
using static Aibou.Benchmarks.MmoArenaNetwork;

namespace Aibou.Benchmarks;

internal static class MmoArenaHud
{
    private static readonly Color4 Panel = new(.012f, .034f, .07f, .93f);
    private static readonly Color4 Cyan = new(.1f, .91f, 1);
    private static readonly Color4 Amber = new(1, .65f, .11f);
    private static readonly Color4 Muted = new(.46f, .61f, .75f);
    private static readonly Color4 Grid = new(.09f, .21f, .3f);

    internal static void Draw(UiOverlayPass ui, RendererSubsystem renderer, View view, double fps, double kbps, long alloc)
    {
        var options = renderer.Options;
        ui.DpiScale = MathF.Min(options.Width / 1280f, options.Height / 720f);
        float width = options.Width / ui.DpiScale, height = options.Height / ui.DpiScale;
        Vector4 clip = Vector4.Transform(new Vector4(view.Poses[0].Position + Vector3.UnitY * 2.25f, 1),
            renderer.Scene.Camera.UnjitteredViewProjectionMatrix);
        if (view.Scoped[0] && clip.W > 0)
        {
            var label = new Vector2(width * (.5f + .5f * clip.X / clip.W), height * (.5f - .5f * clip.Y / clip.W));
            ui.DrawRect(label - new Vector2(18, 16), new(36, 16), Panel);
            ui.DrawText(label - new Vector2(15, 13), "P00", Amber, 1.25f);
            ui.DrawRect(label - new Vector2(18, 0), new(36, 2), Amber);
        }
        ui.DrawRect(default, new(width, 48), Panel);
        ui.DrawRect(new(0, 48), new(width, 2), Cyan);
        ui.DrawRect(new(16, 11), new(7, 26), Amber);
        ui.DrawText(new(36, 16), "LIVE", Amber, 2);
        Span<char> stats = stackalloc char[128];
        stats.TryWrite(CultureInfo.InvariantCulture,
            $"{Players} PLAYERS | {view.EntityCount:N0} NET ENTITIES | 50ms RTT / 2% LOSS | {kbps:F1} KB/s | {fps:F0} FPS | {alloc} B/frame GC", out int chars);
        ui.DrawText(new(122, 17), stats[..chars], Color4.White, 1.5f);

        const float half = 110, scale = (half - 6) / Radius;
        var center = new Vector2(width - 138, height - 165);
        var corner = center - new Vector2(half);
        ui.DrawRect(corner - new Vector2(7, 35), new(234, 290), Panel);
        ui.DrawRect(corner - new Vector2(7, 35), new(234, 2), Cyan);
        stats.TryWrite(CultureInfo.InvariantCulture, $"RADAR  {view.ScopedPlayers:D2} / {Players} AOI", out chars);
        ui.DrawText(corner + new Vector2(1, -21), stats[..chars], Cyan, 1.5f);
        for (int i = 0; i <= 8; i++)
        {
            ui.DrawRect(corner + new Vector2(0, half * i / 4), new(half * 2, 1), Grid);
            ui.DrawRect(corner + new Vector2(half * i / 4, 0), new(1, half * 2), Grid);
        }
        Vector2 Blip(int i)
        {
            var p = view.Poses[i].Position;
            return center + new Vector2(p.X, p.Z) * scale;
        }
        var own = Blip(0);
        for (int i = 0; i < 180; i++)
        {
            float angle = i * MathF.Tau / 180;
            var p = own + new Vector2(MathF.Sin(angle), MathF.Cos(angle)) * (Interest * scale);
            if (Vector2.Abs(p - center) is { X: < half, Y: < half })
            {
                ui.DrawRect(p, new(1.6f), Cyan);
            }
        }
        for (int i = Players; i < FirstCrystal; i++)
        {
            if (view.Scoped[i] && Vector2.Abs(Blip(i) - center) is { X: < half, Y: < half })
            {
                ui.DrawRect(Blip(i) - Vector2.One, new(2), Amber);
            }
        }
        for (int i = 1; i < Players; i++)
        {
            float size = view.Scoped[i] ? 4 : 3;
            ui.DrawRect(Blip(i) - new Vector2(size / 2), new(size), view.Scoped[i] ? Cyan : Muted);
        }
        ui.DrawRect(own - new Vector2(4), new(8), Amber);
        ui.DrawRect(own - new Vector2(2), new(4), Color4.White);
        ui.DrawText(corner + new Vector2(0, 232), "IN SCOPE", Cyan, 1.25f);
        ui.DrawText(corner + new Vector2(90, 232), "CULLED", Muted, 1.25f);
        ui.DrawText(corner + new Vector2(169, 232), "SHOTS", Amber, 1.25f);
    }
}
