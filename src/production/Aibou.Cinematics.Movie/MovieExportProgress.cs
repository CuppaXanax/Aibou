namespace Aibou.Cinematics.Movie;

/// <summary>Progress snapshot; frame and sample indices are zero-based.</summary>
public readonly record struct MovieExportProgress(MovieExportStage Stage, long FrameIndex, long CompletedFrames, long TotalFrames, int SubframeIndex = 0);
