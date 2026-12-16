namespace Aibou.Plugin.FFmpeg;

/// <summary>Optional codec and seek settings for an FFmpeg transcode operation.</summary>
public sealed record FfmpegTranscodeOptions
{
    /// <summary>Gets or initializes the stream-seek position. Null preserves the full input.</summary>
    public TimeSpan? Seek { get; init; }

    /// <summary>Gets or initializes the requested video encoder, or null to let FFmpeg choose.</summary>
    public string? VideoCodec { get; init; }

    /// <summary>Gets or initializes the requested audio encoder, or null to let FFmpeg choose.</summary>
    public string? AudioCodec { get; init; }
}
