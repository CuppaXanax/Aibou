namespace Aibou.Plugin.FFmpeg;

/// <summary>Audio stream properties discovered by FFprobe.</summary>
public sealed class FfmpegAudioMetadata
{
    internal FfmpegAudioMetadata(
        int sampleRate,
        int channels,
        long sampleFrames,
        string codec,
        string sampleFormat,
        string? channelLayout)
    {
        SampleRate = sampleRate;
        Channels = channels;
        SampleFrames = sampleFrames;
        Codec = codec;
        SampleFormat = sampleFormat;
        ChannelLayout = channelLayout;
    }

    /// <summary>Gets sample frames per second.</summary>
    public int SampleRate { get; }

    /// <summary>Gets the number of interleaved channels.</summary>
    public int Channels { get; }

    /// <summary>Gets the known decoded sample-frame count, or zero when unknown.</summary>
    public long SampleFrames { get; }

    /// <summary>Gets the encoded audio codec name.</summary>
    public string Codec { get; }

    /// <summary>Gets the encoded sample format.</summary>
    public string SampleFormat { get; }

    /// <summary>Gets the channel layout reported by FFprobe, if available.</summary>
    public string? ChannelLayout { get; }
}
