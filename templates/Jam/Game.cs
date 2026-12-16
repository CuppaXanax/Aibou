using Aibou.Content;
using Aibou.Core.Math;
using Aibou.Rendering.Passes;

namespace Jam;

public static class Game
{
    public const string Title = "JamStarter";
    public static readonly Color4 CornflowerBlue = new(100f / 255, 149f / 255, 237f / 255);
    public static ContentManager Content { get; set; } = null!;

    private static bool _held;
    private static int _score;

    public static void Draw(UiOverlayPass ui, float seconds, bool pressed, int width, int height)
    {
        float scale = MathF.Min(width / 320f, height / 180f);
        float x = width / 2f;
        float y = height / 2f;
        float offset = MathF.Sin(seconds * (2 + _score * .2f)) * 112;
        if (pressed && !_held)
        {
            _score = MathF.Abs(offset) <= 16 ? _score + 1 : 0;
        }

        _held = pressed;

        Color4 ink = new(.08f, .12f, .28f);
        ui.DrawRect(new(x - 120 * scale, y - scale), new(240 * scale, 2 * scale), ink);
        ui.DrawRect(new(x - 16 * scale, y - 12 * scale), new(32 * scale, 24 * scale), Color4.White);
        ui.DrawRect(new(x + (offset - 4) * scale, y - 8 * scale), new(8 * scale, 16 * scale), ink);
        ui.DrawText(new(x - 100 * scale, y + 32 * scale), "SPACE OR TAP IN THE WHITE", ink, scale);
        Span<char> label = stackalloc char[12];
        if (_score.TryFormat(label, out int length))
        {
            ui.DrawText(new(x - 8 * length * scale, y - 48 * scale), label[..length], Color4.White, 2 * scale);
        }
    }
}
