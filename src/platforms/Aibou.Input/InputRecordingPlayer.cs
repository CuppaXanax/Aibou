using System.Numerics;
using Aibou.Platform;

namespace Aibou.Input;

/// <summary>Replays the captured frames of an <see cref="InputRecording"/> as an <see cref="IInputState"/>.</summary>
public sealed class InputRecordingPlayer : IInputState
{
    private readonly IReadOnlyList<InputRecordingFrame> _frames;
    private readonly int _frameCount;
    private int _frameIndex = -1;
    private InputRecordingFrame _current;

    internal InputRecordingPlayer(IReadOnlyList<InputRecordingFrame> frames, int frameCount)
    {
        _frames = frames;
        _frameCount = frameCount;
    }

    /// <summary>Gets the zero-based current frame index, or -1 when not positioned on a frame.</summary>
    public int CurrentFrameIndex => _frameIndex < _frameCount ? _frameIndex : -1;

    /// <summary>Advances to the next recorded frame, returning false after the recording ends.</summary>
    public bool MoveNext()
    {
        if (_frameIndex + 1 >= _frameCount)
        {
            _frameIndex = _frameCount;
            _current = default;
            return false;
        }

        _current = _frames[++_frameIndex];
        return true;
    }

    /// <summary>Resets playback to the position before the first frame.</summary>
    public void Reset()
    {
        _frameIndex = -1;
        _current = default;
    }

    /// <inheritdoc />
    public bool IsKeyDown(KeyCode key) => _current.IsKeyDown(key);
    /// <inheritdoc />
    public bool WasKeyPressed(KeyCode key) => _current.WasKeyPressed(key);
    /// <inheritdoc />
    public bool WasKeyReleased(KeyCode key) => _current.WasKeyReleased(key);
    /// <inheritdoc />
    public bool IsMouseButtonDown(MouseButton button) => _current.IsMouseButtonDown(button);
    /// <inheritdoc />
    public bool WasMouseButtonPressed(MouseButton button) => _current.WasMouseButtonPressed(button);
    /// <inheritdoc />
    public bool WasMouseButtonReleased(MouseButton button) => _current.WasMouseButtonReleased(button);
    /// <inheritdoc />
    public Vector2 MousePosition => _current.MousePosition;
    /// <inheritdoc />
    public Vector2 MouseDelta => _current.MouseDelta;
    /// <inheritdoc />
    public float ScrollWheelDelta => _current.ScrollWheelDelta;
    /// <inheritdoc />
    public GamepadState GetGamepad(int controllerIndex = 0) => _current.GetGamepad(controllerIndex);
}
