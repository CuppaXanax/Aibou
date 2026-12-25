namespace Aibou.Cinematics.Movie;

/// <summary>Immutable export settings. Frame indices start at zero and frame intervals are half-open.</summary>
public sealed record MovieExportOptions
{
    /// <summary>Directory receiving the manifest, numbered images, and audio.wav.</summary>
    public required string OutputDirectory { get; init; }
    /// <summary>Stable identity for the authored sequence and all visual evaluator inputs.</summary>
    public required string SequenceFingerprint { get; init; }
    /// <summary>Stable identity for the audio arrangement, clips, and mixer configuration.</summary>
    public required string AudioFingerprint { get; init; }
    /// <summary>Frame dimensions in pixels.</summary>
    public required int Width { get; init; }
    /// <summary>Frame dimensions in pixels.</summary>
    public required int Height { get; init; }
    /// <summary>Exact frames per second.</summary>
    public required Aibou.Core.Time.FrameRate FrameRate { get; init; }
    /// <summary>Absolute first frame index; output spans [StartFrame, StartFrame + FrameCount).</summary>
    public long StartFrame { get; init; }
    /// <summary>Number of output frames.</summary>
    public required long FrameCount { get; init; }
    /// <summary>Sequential frames evaluated before StartFrame to establish evaluator history, without writing outputs.</summary>
    public int WarmupFrames { get; init; }
    /// <summary>Temporal samples averaged into each output pixel; must be positive.</summary>
    public int Supersampling { get; init; } = 1;
    /// <summary>Independent deterministic spatial samples per temporal sample; must be positive.</summary>
    public int SpatialSamples { get; init; } = 1;
    /// <summary>Positive integer multiplier for both evaluator dimensions. Resolves each block in linear light before encoding.</summary>
    public int RenderScale { get; init; } = 1;
    /// <summary>Shutter duration as a fraction of a frame, in [0, 1].</summary>
    public double ShutterFraction { get; init; } = 1;
    /// <summary>Shutter opening offset from each frame start, measured in frames.</summary>
    public double ShutterOffset { get; init; }
    /// <summary>PCM WAV sample rate.</summary>
    public int AudioSampleRate { get; init; } = 48000;
    /// <summary>Maximum frames supplied to one AudioMixer.MixFrame call.</summary>
    public int AudioBlockFrames { get; init; } = 1024;
    /// <summary>Image format for each frame.</summary>
    public MovieImageFormat ImageFormat { get; init; } = MovieImageFormat.Png;
    /// <summary>Optional deterministic transform of accumulated linear straight-alpha pixels, invoked for PNG frames before sRGB encoding.</summary>
    public MoviePngDisplayTransform? PngDisplayTransform { get; init; }
    /// <summary>Stable identity for <see cref="PngDisplayTransform"/>; required when a display transform is configured.</summary>
    public string PngDisplayTransformFingerprint { get; init; } = string.Empty;
    /// <summary>Named camera/render-pass outputs, each written under its output name.</summary>
    public IReadOnlyList<MovieOutputJob> OutputJobs { get; init; } = MovieOutputJob.DefaultJobs;
    /// <summary>Frame indices where the shot changes and view/history accumulation must reset.</summary>
    public IReadOnlyList<long> CutFrames { get; init; } = Array.Empty<long>();
    /// <summary>Resume only from a matching validated manifest when true.</summary>
    public bool Resume { get; init; }
}
