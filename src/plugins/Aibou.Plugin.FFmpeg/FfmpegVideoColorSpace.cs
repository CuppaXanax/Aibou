namespace Aibou.Plugin.FFmpeg;

/// <summary>Source YCbCr matrix interpretation for video-to-RGBA conversion.</summary>
public enum FfmpegVideoColorSpace
{
    /// <summary>Use the color-space metadata embedded in the input.</summary>
    Auto,

    /// <summary>Interpret source pixels using BT.601.</summary>
    Bt601,

    /// <summary>Interpret source pixels using BT.709.</summary>
    Bt709,

    /// <summary>Interpret source pixels using BT.2020.</summary>
    Bt2020
}
