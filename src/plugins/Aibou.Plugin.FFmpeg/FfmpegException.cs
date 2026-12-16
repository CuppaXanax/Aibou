namespace Aibou.Plugin.FFmpeg;

/// <summary>Indicates that an FFmpeg invocation failed.</summary>
public sealed class FfmpegException : Exception
{
    /// <summary>Creates an exception without process diagnostics.</summary>
    public FfmpegException()
        : this(-1, string.Empty)
    {
    }

    /// <summary>Creates an exception with a message.</summary>
    public FfmpegException(string message)
        : base(message)
    {
        ExitCode = -1;
        Diagnostics = message;
    }

    /// <summary>Creates an exception with a message and inner exception.</summary>
    public FfmpegException(string message, Exception innerException)
        : base(message, innerException)
    {
        ExitCode = -1;
        Diagnostics = message;
    }

    /// <summary>Creates an exception for a failed FFmpeg invocation.</summary>
    public FfmpegException(int exitCode, string diagnostics)
        : base($"FFmpeg exited with code {exitCode}: {diagnostics}")
    {
        ExitCode = exitCode;
        Diagnostics = diagnostics;
    }

    /// <summary>Gets the process exit code.</summary>
    public int ExitCode { get; }

    /// <summary>Gets FFmpeg diagnostic output.</summary>
    public string Diagnostics { get; }
}
