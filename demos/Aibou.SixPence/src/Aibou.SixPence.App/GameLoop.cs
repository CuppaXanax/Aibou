using Aibou.Core.Hosting;
using Aibou.Platform;
using Aibou.Rendering;
using Aibou.Rendering.Passes;

namespace SixPence;

public sealed class GameLoop(Game game, IAibouServiceProvider services, Action refresh, bool smoke) : IFrameMiddleware
{
    readonly RendererSubsystem renderer = services.GetRequiredService<RendererSubsystem>();
    readonly UiOverlayPass ui = services.GetRequiredService<UiOverlayPass>();
    readonly IInputState input = services.GetRequiredService<IInputState>();
    readonly IWindow window = services.GetRequiredService<IWindow>();
    long start;
    int frames;

    public void Invoke(FrameContext context, FrameDelegate next)
    {
        if (frames++ == 0)
        {
            start = Environment.TickCount64;
            if (smoke)
            {
                game.Live.Rig.Volume = .08f;
                game.Live.Rig.Harmony = true;
                game.Live.Keys.Send(0x704590);
            }
        }
        refresh();
        game.Drawn = ui.QuadsDrawnLastFrame;
        game.Dropped += ui.DroppedQuadsLastFrame;
        if ((smoke && Environment.TickCount64 - start > 7000) || (window.HasFocus && input.WasKeyPressed(KeyCode.Escape)))
        {
            Console.WriteLine($"Window: {frames} frames, {game.Drawn} last quads, {game.Dropped} dropped, {game.Live.Messages} MIDI/song messages");
            context.ShouldExit = true;
            return;
        }
        game.Update(input, window.HasFocus, renderer.Options.Width, renderer.Options.Height);
        game.Draw(ui);
        next(context);
    }
}
