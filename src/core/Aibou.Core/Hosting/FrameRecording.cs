namespace Aibou.Core.Hosting;

/// <summary>Stores frame deltas for replay through an Aibou host.</summary>
/// <remarks>Only frame timing is recorded; replaying it does not capture input or other nondeterministic state.</remarks>
public sealed class FrameRecording
{
    private readonly List<double> _frameDeltasSeconds = [];

    /// <summary>Gets the number of successfully completed recorded frames.</summary>
    public int Count => _frameDeltasSeconds.Count;

    /// <summary>Gets the recorded elapsed time in seconds for the frame at <paramref name="index"/>.</summary>
    public double this[int index] => _frameDeltasSeconds[index];

    /// <summary>Replays the captured frame deltas on <paramref name="host"/>.</summary>
    /// <returns>The number of frames replayed before the host requested exit.</returns>
    public int Replay(IAibouHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        int frameCount = _frameDeltasSeconds.Count;
        int replayed = 0;
        for (; replayed < frameCount && !host.IsExitRequested; replayed++)
        {
            host.Tick(_frameDeltasSeconds[replayed]);
        }

        return replayed;
    }

    internal void Record(double deltaTimeSeconds) => _frameDeltasSeconds.Add(deltaTimeSeconds);
}
