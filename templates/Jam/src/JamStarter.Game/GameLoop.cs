using Aibou.Content;
using Aibou.Core.Hosting;
using Aibou.Core.Time;
using Aibou.Platform;
using Aibou.Rendering;
using Aibou.Rendering.Passes;

namespace JamStarter;

public sealed class GameLoop(Game game, IAibouServiceProvider services) : IFrameMiddleware
{
    private readonly SimulationClock _clock = services.GetRequiredService<SimulationClock>();
    private readonly IContentManager _content = services.GetRequiredService<IContentManager>();
    private readonly RendererSubsystem? _renderer = services.GetService<RendererSubsystem>();
    private readonly UiOverlayPass? _ui = services.GetService<UiOverlayPass>();
    private readonly IInputState? _input = services.GetService<AibouRunOptions>()?.Mode == AibouRunMode.Verify
        ? null
        : services.GetService<IInputState>();
    private readonly IWindow? _window = services.GetService<IWindow>();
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
        ReadInput(context);
        if (context.ShouldExit)
        {
            return;
        }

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

    private void ReadInput(FrameContext context)
    {
        if (_input is null)
        {
            return;
        }

        bool hasFocus = _window?.HasFocus == true;
        var pad = hasFocus ? _input.GetGamepad() : default;
        if (hasFocus && (_input.WasKeyPressed(KeyCode.Escape) || pad.IsPressed(GamepadButtons.Back)))
        {
            context.ShouldExit = true;
        }

        float move = MathF.Abs(pad.LeftStick.X) > .15f ? pad.LeftStick.X : 0;
        bool pressed = pad.IsPressed(GamepadButtons.A);
        if (hasFocus)
        {
            if (_input.IsKeyDown(KeyCode.A) || _input.IsKeyDown(KeyCode.Left))
            {
                move--;
            }
            if (_input.IsKeyDown(KeyCode.D) || _input.IsKeyDown(KeyCode.Right))
            {
                move++;
            }
            if (_input.IsMouseButtonDown(MouseButton.Left) && _renderer is not null)
            {
                move = _input.MousePosition.X < _renderer.Options.Width / 2f ? -1 : 1;
            }

            pressed |= _input.IsKeyDown(KeyCode.Space) || _input.IsMouseButtonDown(MouseButton.Left);
        }

        SetInput(move, pressed);
    }
}
