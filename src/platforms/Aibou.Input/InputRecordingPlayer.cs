using System.Numerics;
using Aibou.Platform;

namespace Aibou.Input;

/// <summary>Replays the captured frames of an <see cref="InputRecording"/> as an <see cref="IInputState"/>.</summary>
public sealed class InputRecordingPlayer : IInputState
{
    private readonly IReadOnlyList<InputRecordingFrame> _frames;
    private readonly int _frameCount;
    private int _frameIndex = -1;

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
            return false;
        }

        _frameIndex++;
        return true;
    }

    /// <summary>Resets playback to the position before the first frame.</summary>
    public void Reset() => _frameIndex = -1;

    /// <inheritdoc />
    public bool IsKeyDown(KeyCode key) => Current?.IsKeyDown(key) ?? false;
    /// <inheritdoc />
    public bool WasKeyPressed(KeyCode key) => Current?.WasKeyPressed(key) ?? false;
    /// <inheritdoc />
    public bool WasKeyReleased(KeyCode key) => Current?.WasKeyReleased(key) ?? false;
    /// <inheritdoc />
    public bool IsMouseButtonDown(MouseButton button) => Current?.IsMouseButtonDown(button) ?? false;
    /// <inheritdoc />
    public bool WasMouseButtonPressed(MouseButton button) => Current?.WasMouseButtonPressed(button) ?? false;
    /// <inheritdoc />
    public bool WasMouseButtonReleased(MouseButton button) => Current?.WasMouseButtonReleased(button) ?? false;
    /// <inheritdoc />
    public Vector2 MousePosition => Current?.MousePosition ?? Vector2.Zero;
    /// <inheritdoc />
    public Vector2 MouseDelta => Current?.MouseDelta ?? Vector2.Zero;
    /// <inheritdoc />
    public float ScrollWheelDelta => Current?.ScrollWheelDelta ?? 0f;
    /// <inheritdoc />
    public GamepadState GetGamepad(int controllerIndex = 0) => Current?.GetGamepad(controllerIndex) ?? default;

    private InputRecordingFrame? Current =>
        (uint)_frameIndex < (uint)_frameCount ? _frames[_frameIndex] : null;
}
