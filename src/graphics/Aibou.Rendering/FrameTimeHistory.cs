namespace Aibou.Rendering;

internal sealed class FrameTimeHistory
{
    private bool _hasRenderedFrame;
    private ulong _lastFrameIndex;
    private uint _lastResetVersion;
    private float _lastRenderedTime;
    private FrameTimeSample _pending;
    private ulong _pendingFrameIndex;

    internal FrameTimeSample BeginFrame(ulong frameIndex, double totalTimeSeconds, uint resetVersion)
    {
        float currentTime = (float)totalTimeSeconds;
        bool currentTimeValid = double.IsFinite(totalTimeSeconds) && float.IsFinite(currentTime);
        if (!currentTimeValid)
        {
            currentTime = _hasRenderedFrame ? _lastRenderedTime : 0f;
        }

        bool hasHistory = _hasRenderedFrame
            && frameIndex > _lastFrameIndex
            && resetVersion == _lastResetVersion
            && currentTimeValid
            && currentTime >= _lastRenderedTime;
        float previousTime = hasHistory ? _lastRenderedTime : currentTime;

        _pendingFrameIndex = frameIndex;
        _pending = new FrameTimeSample(currentTime, previousTime, hasHistory);
        return _pending;
    }

    internal void CommitRenderedFrame(uint resetVersion)
    {
        _lastRenderedTime = _pending.CurrentSeconds;
        _lastFrameIndex = _pendingFrameIndex;
        _lastResetVersion = resetVersion;
        _hasRenderedFrame = true;
    }
}
