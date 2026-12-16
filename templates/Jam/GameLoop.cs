using Aibou.Content;
using Aibou.Core.Hosting;
using Aibou.Core.Time;
using Aibou.Rendering;
using Aibou.Rendering.Passes;

namespace Jam;

public sealed class GameLoop(Game game, IAibouServiceProvider services) : IFrameMiddleware
{
    private readonly SimulationClock _clock = services.GetRequiredService<SimulationClock>();
    private readonly IContentManager _content = services.GetRequiredService<IContentManager>();
    private readonly RendererSubsystem? _renderer = services.GetService<RendererSubsystem>();
    private readonly UiOverlayPass? _ui = services.GetService<UiOverlayPass>();
    private float _move;
    private bool _held;
    private bool _jump;

    public void SetInput(float move, bool held)
    {
        _move = Math.Clamp(move, -1, 1);
        // Keep the edge across render frames with no simulation step.
        _jump |= held && !_held;
        _held = held;
    }

    public void Invoke(FrameContext context, FrameDelegate next)
    {
        while (_clock.TryConsumeFixedStep())
        {
            game.Update(_clock.FixedDeltaTime, _move, _jump);
            _jump = false;
        }

        if (_renderer is not null && _ui is not null)
        {
            game.Draw(_ui, _content, (int)_renderer.Options.Width, (int)_renderer.Options.Height);
        }
        next(context);
    }
}
