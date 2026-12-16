namespace Aibou.Plugin.FFmpeg;

/// <summary>Source video sample range for video-to-RGBA conversion.</summary>
public enum FfmpegVideoColorRange
{
    /// <summary>Use the color-range metadata embedded in the input.</summary>
    Auto,

    /// <summary>Interpret source values as limited/TV range.</summary>
    Limited,

    /// <summary>Interpret source values as full/PC range.</summary>
    Full
}
