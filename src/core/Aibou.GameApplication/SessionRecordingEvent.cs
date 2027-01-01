namespace Aibou.GameApplication;

/// <summary>Input held for a run of frames, or a choice made just before <see cref="Frame"/> advances.</summary>
internal sealed record SessionRecordingEvent
{
    public int Frame { get; init; }
    public int? Frames { get; init; }
    public string[]? Hold { get; init; }
    public float[]? Pointer { get; init; }
    public string? Choose { get; init; }
}
