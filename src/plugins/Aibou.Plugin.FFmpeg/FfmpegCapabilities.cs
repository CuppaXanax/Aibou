using System.Collections.Frozen;

namespace Aibou.Plugin.FFmpeg;

/// <summary>Encoder, decoder and muxer capabilities reported by a specific FFmpeg executable.</summary>
public sealed class FfmpegCapabilities
{
    /// <summary>Creates a capability snapshot.</summary>
    public FfmpegCapabilities(
        IEnumerable<string> muxers,
        IEnumerable<string> demuxers,
        IEnumerable<string> videoEncoders,
        IEnumerable<string> audioEncoders,
        IEnumerable<string> videoDecoders,
        IEnumerable<string> audioDecoders)
    {
        ArgumentNullException.ThrowIfNull(muxers);
        ArgumentNullException.ThrowIfNull(demuxers);
        ArgumentNullException.ThrowIfNull(videoEncoders);
        ArgumentNullException.ThrowIfNull(audioEncoders);
        ArgumentNullException.ThrowIfNull(videoDecoders);
        ArgumentNullException.ThrowIfNull(audioDecoders);
        Muxers = muxers.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
        Demuxers = demuxers.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
        VideoEncoders = videoEncoders.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
        AudioEncoders = audioEncoders.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
        VideoDecoders = videoDecoders.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
        AudioDecoders = audioDecoders.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
        Containers = Muxers.Concat(Demuxers).ToFrozenSet(StringComparer.OrdinalIgnoreCase);
        Encoders = VideoEncoders.Concat(AudioEncoders).ToFrozenSet(StringComparer.OrdinalIgnoreCase);
        Decoders = VideoDecoders.Concat(AudioDecoders).ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Gets recognized muxer or demuxer names.</summary>
    public IReadOnlySet<string> Containers { get; }

    /// <summary>Gets recognized muxer names.</summary>
    public IReadOnlySet<string> Muxers { get; }

    /// <summary>Gets recognized demuxer names.</summary>
    public IReadOnlySet<string> Demuxers { get; }

    /// <summary>Gets encoder names.</summary>
    public IReadOnlySet<string> Encoders { get; }

    /// <summary>Gets video encoder names.</summary>
    public IReadOnlySet<string> VideoEncoders { get; }

    /// <summary>Gets audio encoder names.</summary>
    public IReadOnlySet<string> AudioEncoders { get; }

    /// <summary>Gets decoder names.</summary>
    public IReadOnlySet<string> Decoders { get; }

    /// <summary>Gets video decoder names.</summary>
    public IReadOnlySet<string> VideoDecoders { get; }

    /// <summary>Gets audio decoder names.</summary>
    public IReadOnlySet<string> AudioDecoders { get; }

    /// <summary>Checks whether the container and codec can encode the specified stream kind.</summary>
    public bool CanEncode(Aibou.Media.MediaFormat format) =>
        SupportsKind(format)
        && Muxers.Contains(format.Container)
        && (format.Kind == Aibou.Media.MediaStreamKind.Video
            ? VideoEncoders.Contains(format.Codec)
            : AudioEncoders.Contains(format.Codec));

    /// <summary>Checks whether the container and codec can decode the specified stream kind.</summary>
    public bool CanDecode(Aibou.Media.MediaFormat format) =>
        SupportsKind(format)
        && Demuxers.Contains(format.Container)
        && (format.Kind == Aibou.Media.MediaStreamKind.Video
            ? VideoDecoders.Contains(format.Codec)
            : AudioDecoders.Contains(format.Codec));

    private static bool SupportsKind(Aibou.Media.MediaFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        return format.Kind is Aibou.Media.MediaStreamKind.Audio or Aibou.Media.MediaStreamKind.Video;
    }
}
