namespace Aibou.Core.Hosting;

/// <summary>Records elapsed frame times after downstream frame middleware completes successfully.</summary>
public sealed class FrameRecordingMiddleware(FrameRecording recording) : IFrameMiddleware
{
    private readonly FrameRecording _recording = recording ?? throw new ArgumentNullException(nameof(recording));

    /// <inheritdoc />
    public void Invoke([Aibou.Core.Diagnostics.FrameScoped] FrameContext context, FrameDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);
        next(context);
        _recording.Record(context.DeltaTimeSeconds);
    }
}
