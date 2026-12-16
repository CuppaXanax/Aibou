using Aibou.Platform;

namespace Aibou.Input;

/// <summary>Stores raw input snapshots for deterministic playback through the input pipeline.</summary>
public sealed class InputRecording
{
    private readonly List<InputRecordingFrame> _frames = [];

    /// <summary>Gets the number of captured input frames.</summary>
    public int FrameCount => _frames.Count;

    /// <summary>Captures the current keyboard, mouse, and gamepad state as the next recording frame.</summary>
    public void CaptureFrame(IInputState source)
    {
        ArgumentNullException.ThrowIfNull(source);
        _frames.Add(InputRecordingFrame.Capture(source));
    }

    /// <summary>Creates a player for the frames captured so far. Later captures do not extend playback.</summary>
    public InputRecordingPlayer CreatePlayer() => new(_frames, _frames.Count);
}
