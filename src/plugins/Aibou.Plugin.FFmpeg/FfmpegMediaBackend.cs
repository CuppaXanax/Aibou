using System.Diagnostics;
using System.Globalization;
using Aibou.Core.Time;
using Aibou.Media;

namespace Aibou.Plugin.FFmpeg;

/// <summary>Uses the installed FFmpeg command-line executable for real media conversion and muxing.</summary>
public sealed class FfmpegMediaBackend
{
    private readonly string _executablePath;

    /// <summary>Creates a backend using the executable found through PATH by default.</summary>
    public FfmpegMediaBackend(string executablePath = "ffmpeg")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        _executablePath = executablePath;
    }

    /// <summary>Gets whether this process backend is available on the current platform.</summary>
    public static bool IsSupported => !OperatingSystem.IsBrowser();

    /// <summary>Reads actual muxer, encoder and decoder support from the configured executable.</summary>
    public async Task<FfmpegCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken = default)
    {
        EnsureSupported();
        ProcessOutput formats = await RunProcessAsync(["-hide_banner", "-formats"], cancellationToken, quiet: false).ConfigureAwait(false);
        ProcessOutput encoders = await RunProcessAsync(["-hide_banner", "-encoders"], cancellationToken, quiet: false).ConfigureAwait(false);
        ProcessOutput decoders = await RunProcessAsync(["-hide_banner", "-decoders"], cancellationToken, quiet: false).ConfigureAwait(false);
        string formatOutput = formats.Text;
        string encoderOutput = encoders.Text;
        string decoderOutput = decoders.Text;
        return new FfmpegCapabilities(
            ParseFormats(formatOutput, 'E'),
            ParseFormats(formatOutput, 'D'),
            ParseCodecs(encoderOutput, 'V'),
            ParseCodecs(encoderOutput, 'A'),
            ParseCodecs(decoderOutput, 'V'),
            ParseCodecs(decoderOutput, 'A'));
    }

    /// <summary>Checks that FFmpeg reports support for the requested output format.</summary>
    public async Task<MediaFormat> NegotiateOutputAsync(
        MediaFormat requested,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requested);
        FfmpegCapabilities capabilities = await GetCapabilitiesAsync(cancellationToken).ConfigureAwait(false);
        if (!capabilities.CanEncode(requested))
        {
            throw new NotSupportedException(
                $"FFmpeg cannot encode {requested.Kind} as {requested.Codec} in {requested.Container}.");
        }

        return requested;
    }

    /// <summary>Decodes the first audio stream to signed 16-bit little-endian interleaved PCM.</summary>
    public async Task DecodeAudioToPcmAsync(
        string inputPath,
        string outputPath,
        int sampleRate,
        int channels,
        CancellationToken cancellationToken = default)
    {
        ValidatePath(inputPath, nameof(inputPath), mustExist: true);
        ValidatePath(outputPath, nameof(outputPath), mustExist: false);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channels);
        await RunCheckedAsync(
            [
                "-y", "-i", inputPath, "-map", "0:a:0", "-vn",
                "-c:a", "pcm_s16le", "-ar", sampleRate.ToString(CultureInfo.InvariantCulture),
                "-ac", channels.ToString(CultureInfo.InvariantCulture), "-f", "s16le", outputPath
            ],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Encodes interleaved signed 16-bit little-endian PCM using the requested audio codec.</summary>
    public async Task EncodePcmAsync(
        string inputPath,
        string outputPath,
        int sampleRate,
        int channels,
        string codec,
        CancellationToken cancellationToken = default)
    {
        ValidatePath(inputPath, nameof(inputPath), mustExist: true);
        ValidatePath(outputPath, nameof(outputPath), mustExist: false);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channels);
        ArgumentException.ThrowIfNullOrWhiteSpace(codec);
        await RunCheckedAsync(
            [
                "-y", "-f", "s16le", "-ar", sampleRate.ToString(CultureInfo.InvariantCulture),
                "-ac", channels.ToString(CultureInfo.InvariantCulture), "-i", inputPath,
                "-c:a", codec, outputPath
            ],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Decodes and re-encodes input streams, optionally beginning at an absolute media seek offset.</summary>
    public async Task TranscodeAsync(
        string inputPath,
        string outputPath,
        FfmpegTranscodeOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ValidatePath(inputPath, nameof(inputPath), mustExist: true);
        ValidatePath(outputPath, nameof(outputPath), mustExist: false);
        options ??= new FfmpegTranscodeOptions();
        if (options.Seek is { } seek && seek < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Seek must not be negative.");
        }

        List<string> args = ["-y"];
        if (options.Seek is { } position)
        {
            args.AddRange(["-ss", position.TotalSeconds.ToString("0.#########", CultureInfo.InvariantCulture)]);
        }

        args.AddRange(["-i", inputPath, "-map", "0"]);
        if (!string.IsNullOrWhiteSpace(options.VideoCodec))
        {
            args.AddRange(["-c:v", options.VideoCodec]);
        }

        if (!string.IsNullOrWhiteSpace(options.AudioCodec))
        {
            args.AddRange(["-c:a", options.AudioCodec]);
        }

        args.Add(outputPath);
        await RunCheckedAsync(args, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Muxes the first video stream and first audio stream into a new output file.</summary>
    public async Task MuxAsync(
        string videoPath,
        string audioPath,
        string outputPath,
        string videoCodec = "copy",
        string audioCodec = "aac",
        CancellationToken cancellationToken = default)
    {
        ValidatePath(videoPath, nameof(videoPath), mustExist: true);
        ValidatePath(audioPath, nameof(audioPath), mustExist: true);
        ValidatePath(outputPath, nameof(outputPath), mustExist: false);
        ArgumentException.ThrowIfNullOrWhiteSpace(videoCodec);
        ArgumentException.ThrowIfNullOrWhiteSpace(audioCodec);
        await RunCheckedAsync(
            [
                "-y", "-i", videoPath, "-i", audioPath,
                "-map", "0:v:0", "-map", "1:a:0",
                "-c:v", videoCodec, "-c:a", audioCodec, "-shortest", outputPath
            ],
            cancellationToken).ConfigureAwait(false);
    }

    private async Task RunCheckedAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        ProcessOutput output = await RunProcessAsync(arguments, cancellationToken).ConfigureAwait(false);
        if (output.ExitCode != 0)
        {
            throw new FfmpegException(output.ExitCode, output.Text.Trim());
        }
    }

    private async Task<ProcessOutput> RunProcessAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        bool quiet = true)
    {
        EnsureSupported();
        ProcessStartInfo startInfo = new(_executablePath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-nostdin");
        if (quiet)
        {
            startInfo.ArgumentList.Add("-v");
            startInfo.ArgumentList.Add("error");
        }
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using Process process = new() { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                throw new InvalidOperationException($"Could not start FFmpeg executable '{_executablePath}'.");
            }
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            throw new InvalidOperationException($"Could not start FFmpeg executable '{_executablePath}'.", exception);
        }

        Task<string> stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                if (!process.HasExited)
                {
                    throw;
                }
            }

            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        string output = await stdout.ConfigureAwait(false);
        string diagnostics = await stderr.ConfigureAwait(false);
        return new ProcessOutput(process.ExitCode, string.Concat(output, Environment.NewLine, diagnostics));
    }

    private static IEnumerable<string> ParseFormats(string output, char direction)
    {
        foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = line.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2 || fields[0].Length == 0)
            {
                continue;
            }

            string flags = fields[0];
            if (!flags.All(character => character is 'D' or 'E')
                || flags.IndexOf(direction.ToString(), StringComparison.Ordinal) < 0)
            {
                continue;
            }

            foreach (string name in fields[1].Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                yield return name;
            }
        }
    }

    private static IEnumerable<string> ParseCodecs(string output, char kind)
    {
        foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = line.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length >= 2 && fields[0].Length > 0 && fields[0][0] == kind)
            {
                yield return fields[1];
            }
        }
    }

    private static void ValidatePath(string path, string parameterName, bool mustExist)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path, parameterName);
        if (mustExist && !File.Exists(path))
        {
            throw new FileNotFoundException("Media input file was not found.", path);
        }
    }

    private static void EnsureSupported()
    {
        if (!IsSupported)
        {
            throw new PlatformNotSupportedException("The FFmpeg process backend is unavailable in browser runtimes.");
        }
    }

    private readonly record struct ProcessOutput(int ExitCode, string Text);
}
