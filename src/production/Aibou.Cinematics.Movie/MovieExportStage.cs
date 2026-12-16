namespace Aibou.Cinematics.Movie;

/// <summary>Export stage reported to a caller.</summary>
public enum MovieExportStage
{
    /// <summary>Replaying completed frames to restore evaluator history on resume.</summary>
    ReplayingHistory,
    /// <summary>Evaluating and encoding an image frame.</summary>
    RenderingFrame,
    /// <summary>Mixing and writing the WAV stream.</summary>
    MixingAudio,
    /// <summary>All outputs have been verified and written.</summary>
    Completed,
    /// <summary>Evaluating pre-roll frames to establish history before the requested output start.</summary>
    WarmingUp = 4,
}
