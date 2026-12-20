namespace Aibou.Cinematics.Vector.Movie;

/// <summary>Completed vector export paths and verified cache-use evidence.</summary>
public sealed record VectorMovieExportResult
{
    internal VectorMovieExportResult(
        string moviePath,
        string audioPath,
        string manifestPath,
        int totalFrames,
        int renderedFrames,
        int reusedFrames,
        int renderedShots,
        int reusedShots,
        bool audioReused,
        bool movieReused,
        IReadOnlyList<VectorMovieShotResult> shots)
    {
        MoviePath = moviePath;
        AudioPath = audioPath;
        ManifestPath = manifestPath;
        TotalFrames = totalFrames;
        RenderedFrames = renderedFrames;
        ReusedFrames = reusedFrames;
        RenderedShots = renderedShots;
        ReusedShots = reusedShots;
        AudioReused = audioReused;
        MovieReused = movieReused;
        Shots = shots;
    }

    /// <summary>Gets the encoded movie path.</summary>
    public string MoviePath { get; }
    /// <summary>Gets the synchronized 48 kHz mono PCM16 dialogue WAV path.</summary>
    public string AudioPath { get; }
    /// <summary>Gets the manifest path containing input fingerprints and verified output hashes.</summary>
    public string ManifestPath { get; }
    /// <summary>Gets the number of frames across all shots.</summary>
    public int TotalFrames { get; }
    /// <summary>Gets the number of frames drawn during this invocation.</summary>
    public int RenderedFrames { get; }
    /// <summary>Gets the number of frames reused after SHA-256 verification.</summary>
    public int ReusedFrames { get; }
    /// <summary>Gets the number of shots redrawn.</summary>
    public int RenderedShots { get; }
    /// <summary>Gets the number of shots reused after input and output hash verification.</summary>
    public int ReusedShots { get; }
    /// <summary>Gets whether the audio WAV was reused after hash verification.</summary>
    public bool AudioReused { get; }
    /// <summary>Gets whether the MP4 was reused after hash verification.</summary>
    public bool MovieReused { get; }
    /// <summary>Gets the rendered or reused shot frame paths in editorial order.</summary>
    public IReadOnlyList<VectorMovieShotResult> Shots { get; }
}
