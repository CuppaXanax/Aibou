using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Aibou.Core.Time;
using Aibou.Media;

namespace Aibou.Plugin.FFmpeg;

/// <summary>Uses the installed FFmpeg command-line executable for real media conversion and muxing.</summary>
public sealed class FfmpegMediaBackend
{
    private const int MaximumDecodedVideoFrameBytes = 268_435_456;
    private const int MaximumDecodedAudioBlockBytes = 67_108_864;
    private readonly string _executablePath;
    private readonly string _probeExecutablePath;

    /// <summary>Creates a backend using FFmpeg and FFprobe executables found through PATH by default.</summary>
    public FfmpegMediaBackend(string executablePath = "ffmpeg", string probeExecutablePath = "ffprobe")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(probeExecutablePath);
        _executablePath = executablePath;
        _probeExecutablePath = probeExecutablePath;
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

    /// <summary>Opens a frame-indexed video source after probing its stream metadata.</summary>
    public async Task<FfmpegVideoSource> OpenVideoAsync(
        string inputPath,
        CancellationToken cancellationToken = default)
    {
        ValidatePath(inputPath, nameof(inputPath), mustExist: true);
        FfmpegVideoMetadata metadata = await ProbeVideoAsync(inputPath, cancellationToken).ConfigureAwait(false);
        return new FfmpegVideoSource(this, Path.GetFullPath(inputPath), metadata);
    }

    /// <summary>Reads dimensions, frame timing, pixel format and color metadata from FFprobe.</summary>
    public async Task<FfmpegVideoMetadata> ProbeVideoAsync(
        string inputPath,
        CancellationToken cancellationToken = default)
    {
        ValidatePath(inputPath, nameof(inputPath), mustExist: true);
        ProcessOutput output = await RunProcessAsync(
            [
                "-hide_banner", "-select_streams", "v:0", "-show_entries",
                "stream=width,height,avg_frame_rate,r_frame_rate,time_base,nb_frames,pix_fmt,color_space,color_range,color_transfer",
                "-of", "default=noprint_wrappers=1:nokey=0", inputPath
            ],
            cancellationToken,
            executablePath: _probeExecutablePath).ConfigureAwait(false);
        if (output.ExitCode != 0)
        {
            throw new FfmpegException(output.ExitCode, output.Text.Trim());
        }

        return ParseVideoMetadata(output.Text);
    }

    /// <summary>Opens a timestamped audio source after probing its stream metadata.</summary>
    public async Task<FfmpegAudioSource> OpenAudioAsync(
        string inputPath,
        CancellationToken cancellationToken = default)
    {
        ValidatePath(inputPath, nameof(inputPath), mustExist: true);
        FfmpegAudioMetadata metadata = await ProbeAudioAsync(inputPath, cancellationToken).ConfigureAwait(false);
        return new FfmpegAudioSource(this, Path.GetFullPath(inputPath), metadata);
    }

    /// <summary>Reads sample rate, channel layout, codec and known decoded sample count with FFprobe.</summary>
    public async Task<FfmpegAudioMetadata> ProbeAudioAsync(
        string inputPath,
        CancellationToken cancellationToken = default)
    {
        ValidatePath(inputPath, nameof(inputPath), mustExist: true);
        ProcessOutput output = await RunProcessAsync(
            [
                "-hide_banner", "-select_streams", "a:0", "-show_entries",
                "stream=sample_rate,channels,channel_layout,duration_ts,time_base,duration,codec_name,sample_fmt",
                "-of", "default=noprint_wrappers=1:nokey=0", inputPath
            ],
            cancellationToken,
            executablePath: _probeExecutablePath).ConfigureAwait(false);
        if (output.ExitCode != 0)
        {
            throw new FfmpegException(output.ExitCode, output.Text.Trim());
        }

        return ParseAudioMetadata(output.Text);
    }

    /// <summary>
    /// Encodes numbered PNG files as a constant-frame-rate video. When <paramref name="audioPath"/> is set,
    /// the first audio stream is muxed into the output.
    /// </summary>
    public Task EncodePngSequenceAsync(
        string inputPattern,
        string outputPath,
        FrameRate frameRate,
        int startNumber,
        int frameCount,
        string videoCodec = "libx264",
        string? audioPath = null,
        string audioCodec = "aac",
        string pixelFormat = "yuv420p",
        CancellationToken cancellationToken = default) =>
        EncodePngSequenceAsync(inputPattern, outputPath, frameRate, startNumber, frameCount,
            null, null, null, videoCodec, audioPath, audioCodec, pixelFormat, cancellationToken);

    /// <summary>Checks rate control and preset compatibility before rendering. Does not launch FFmpeg or probe installed codecs.</summary>
    public static void ValidateVideoEncoding(int? crf = null, int? videoBitrate = null, string? preset = null, string videoCodec = "libx264")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(videoCodec);
        if (crf is < 0 or > 51)
        {
            throw new ArgumentOutOfRangeException(nameof(crf));
        }

        if (videoBitrate is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(videoBitrate));
        }

        if (crf.HasValue && videoBitrate.HasValue)
        {
            throw new ArgumentException("Select either constant quality or target bitrate.");
        }

        if ((crf.HasValue || preset is not null) && videoCodec != "libx264")
        {
            throw new NotSupportedException("CRF and speed presets require libx264.");
        }

        if (preset is not (null or "ultrafast" or "superfast" or "veryfast" or "faster" or "fast" or "medium" or "slow" or "slower" or "veryslow" or "placebo"))
        {
            throw new ArgumentException("Unknown libx264 preset.", nameof(preset));
        }
    }

    /// <summary>Encodes a PNG sequence with optional libx264 CRF (0-51) and speed preset, or a target bitrate in bits/s instead of CRF.</summary>
    public async Task EncodePngSequenceAsync(
        string inputPattern,
        string outputPath,
        FrameRate frameRate,
        int startNumber,
        int frameCount,
        int? crf,
        int? videoBitrate,
        string? preset,
        string videoCodec = "libx264",
        string? audioPath = null,
        string audioCodec = "aac",
        string pixelFormat = "yuv420p",
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPattern);
        ValidatePath(outputPath, nameof(outputPath), mustExist: false);
        if (frameRate.Numerator <= 0 || frameRate.Denominator <= 0)
        {
            throw new ArgumentException("A valid frame rate is required.", nameof(frameRate));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(startNumber);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameCount);
        ValidateVideoEncoding(crf, videoBitrate, preset, videoCodec);
        ArgumentException.ThrowIfNullOrWhiteSpace(audioCodec);
        ArgumentException.ThrowIfNullOrWhiteSpace(pixelFormat);
        if (audioPath is not null)
        {
            ValidatePath(audioPath, nameof(audioPath), mustExist: true);
        }

        string rate = string.Create(
            CultureInfo.InvariantCulture,
            $"{frameRate.Numerator}/{frameRate.Denominator}");
        List<string> args =
        [
            "-framerate", rate, "-start_number", startNumber.ToString(CultureInfo.InvariantCulture),
            "-i", inputPattern
        ];
        if (audioPath is not null)
        {
            args.AddRange(["-i", audioPath, "-map", "0:v:0", "-map", "1:a:0", "-c:a", audioCodec, "-shortest"]);
        }
        else
        {
            args.AddRange(["-map", "0:v:0", "-an"]);
        }

        args.AddRange([
            "-frames:v", frameCount.ToString(CultureInfo.InvariantCulture),
            "-c:v", videoCodec, "-r", rate, "-pix_fmt", pixelFormat
        ]);
        if (crf is int quality)
        {
            args.AddRange(["-crf", quality.ToString(CultureInfo.InvariantCulture)]);
        }

        if (videoBitrate is int bitrate)
        {
            args.AddRange(["-b:v", bitrate.ToString(CultureInfo.InvariantCulture)]);
        }

        if (preset is not null)
        {
            args.AddRange(["-preset", preset]);
        }

        await RunCheckedAsync(args, outputPath, cancellationToken).ConfigureAwait(false);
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
                "-ac", channels.ToString(CultureInfo.InvariantCulture), "-f", "s16le"
            ],
            outputPath,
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
                "-c:a", codec
            ],
            outputPath,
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

        await RunCheckedAsync(args, outputPath, cancellationToken).ConfigureAwait(false);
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
                "-c:v", videoCodec, "-c:a", audioCodec, "-shortest"
            ],
            outputPath,
            cancellationToken).ConfigureAwait(false);
    }

    internal async Task<MediaBuffer> DecodeVideoFrameRgbaAsync(
        string inputPath,
        FfmpegVideoMetadata metadata,
        long frameIndex,
        FfmpegVideoColorSpace sourceColorSpace,
        FfmpegVideoColorRange sourceColorRange,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frameIndex);
        ArgumentNullException.ThrowIfNull(metadata);
        if (metadata.FrameCount > 0 && frameIndex >= metadata.FrameCount)
        {
            throw new ArgumentOutOfRangeException(nameof(frameIndex));
        }

        long lengthLong = checked((long)metadata.Width * metadata.Height * 4);
        if (lengthLong > MaximumDecodedVideoFrameBytes)
        {
            throw new NotSupportedException($"Decoded RGBA frame exceeds the {MaximumDecodedVideoFrameBytes}-byte frame limit.");
        }

        int length = (int)lengthLong;
        List<string> filters = [$"select=eq(n\\,{frameIndex})", "showinfo"];
        string scaleOptions = BuildScaleOptions(sourceColorSpace, sourceColorRange);
        if (scaleOptions.Length > 0)
        {
            filters.Add($"scale={scaleOptions}");
        }

        filters.Add("format=rgba");
        string filterGraph = string.Join(',', filters);
        RawProcessOutput raw = await RunRawProcessAsync(
            [
                "-v", "info", "-i", inputPath, "-map", "0:v:0", "-vf", filterGraph,
                "-frames:v", "1", "-f", "rawvideo", "-pix_fmt", "rgba", "pipe:1"
            ],
            length,
            requireExact: true,
            cancellationToken,
            quiet: false).ConfigureAwait(false);
        try
        {
            (long pts, long duration) = ParseFrameTimestamp(raw.Diagnostics, frameIndex, metadata);
            string resolvedColorSpace = ColorSpaceName(sourceColorSpace) ?? metadata.ColorSpace ?? "unknown";
            var format = new MediaFormat(
                MediaStreamKind.Video,
                "raw",
                "rawvideo",
                metadata.TimestampRate,
                width: metadata.Width,
                height: metadata.Height,
                pixelFormat: "rgba",
                colorSpace: resolvedColorSpace,
                colorRange: "full",
                transferFunction: metadata.TransferFunction,
                alphaMode: "straight");
            return new MediaBuffer(
                raw.Owner,
                length,
                format,
                new MediaTimestamp(pts, duration, metadata.TimestampRate),
                sourceOrdinal: frameIndex);
        }
        catch
        {
            raw.Owner.Dispose();
            throw;
        }
    }

    internal async Task<MediaBuffer> DecodeAudioBufferAsync(
        string inputPath,
        FfmpegAudioMetadata metadata,
        long startSampleFrame,
        int sampleFrameCount,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentOutOfRangeException.ThrowIfNegative(startSampleFrame);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleFrameCount);
        if (metadata.SampleFrames > 0 && startSampleFrame >= metadata.SampleFrames)
        {
            throw new EndOfStreamException("The requested audio position is at or after end of stream.");
        }

        long requestedEnd = checked(startSampleFrame + sampleFrameCount);
        long endSampleFrame = metadata.SampleFrames > 0
            ? Math.Min(requestedEnd, metadata.SampleFrames)
            : requestedEnd;
        int expectedFrames = checked((int)(endSampleFrame - startSampleFrame));
        long maximumBytesLong = checked((long)expectedFrames * metadata.Channels * sizeof(short));
        if (maximumBytesLong > MaximumDecodedAudioBlockBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleFrameCount), "Decoded audio blocks are limited to 64 MiB.");
        }

        int maximumBytes = (int)maximumBytesLong;
        string filter = string.Create(
            CultureInfo.InvariantCulture,
            $"atrim=start_sample={startSampleFrame}:end_sample={endSampleFrame},asetpts=PTS-STARTPTS");
        RawProcessOutput raw = await RunRawProcessAsync(
            [
                "-i", inputPath, "-map", "0:a:0", "-vn", "-af", filter,
                "-c:a", "pcm_s16le", "-ar", metadata.SampleRate.ToString(CultureInfo.InvariantCulture),
                "-ac", metadata.Channels.ToString(CultureInfo.InvariantCulture), "-f", "s16le", "pipe:1"
            ],
            maximumBytes,
            requireExact: false,
            cancellationToken).ConfigureAwait(false);
        try
        {
            int bytesPerSampleFrame = checked(metadata.Channels * sizeof(short));
            if (raw.Length == 0)
            {
                throw new EndOfStreamException("FFmpeg returned no audio sample frames at the requested position.");
            }

            if (raw.Length % bytesPerSampleFrame != 0)
            {
                throw new InvalidDataException("FFmpeg returned a partial interleaved audio sample frame.");
            }

            int decodedFrames = raw.Length / bytesPerSampleFrame;
            var format = new MediaFormat(
                MediaStreamKind.Audio,
                "raw",
                "pcm_s16le",
                new FrameRate(metadata.SampleRate),
                sampleRate: metadata.SampleRate,
                channels: metadata.Channels,
                sampleFormat: "s16");
            return new MediaBuffer(
                raw.Owner,
                raw.Length,
                format,
                new MediaTimestamp(startSampleFrame, decodedFrames, new FrameRate(metadata.SampleRate)),
                sampleFrames: decodedFrames);
        }
        catch
        {
            raw.Owner.Dispose();
            throw;
        }
    }

    private async Task<ProcessOutput> RunProcessAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        bool quiet = true,
        string? executablePath = null)
    {
        EnsureSupported();
        using Process process = new()
        {
            StartInfo = CreateStartInfo(
                executablePath ?? _executablePath,
                arguments,
                quiet,
                addNoStdin: executablePath is null)
        };
        StartProcess(process);
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TerminateProcess(process);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            throw;
        }

        string output = await stdout.ConfigureAwait(false);
        string diagnostics = await stderr.ConfigureAwait(false);
        return new ProcessOutput(process.ExitCode, string.Concat(output, Environment.NewLine, diagnostics));
    }

    private async Task<RawProcessOutput> RunRawProcessAsync(
        IReadOnlyList<string> arguments,
        int maximumBytes,
        bool requireExact,
        CancellationToken cancellationToken,
        bool quiet = true)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumBytes);
        EnsureSupported();
        IMemoryOwner<byte> owner = MemoryPool<byte>.Shared.Rent(maximumBytes);
        Process? process = null;
        Task<string>? stderr = null;
        bool started = false;
        try
        {
            process = new Process
            {
                StartInfo = CreateStartInfo(_executablePath, arguments, quiet)
            };
            StartProcess(process);
            started = true;
            stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
            int length = 0;
            Memory<byte> payload = owner.Memory[..maximumBytes];
            while (length < maximumBytes)
            {
                int read = await process.StandardOutput.BaseStream
                    .ReadAsync(payload[length..], cancellationToken)
                    .ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                length += read;
            }

            if (length == maximumBytes)
            {
                byte[] trailing = new byte[1];
                int extraBytes = await process.StandardOutput.BaseStream
                    .ReadAsync(trailing, cancellationToken)
                    .ConfigureAwait(false);
                if (extraBytes > 0)
                {
                    throw new InvalidDataException($"FFmpeg output exceeded the {maximumBytes}-byte buffer limit.");
                }
            }

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            string diagnostics = await stderr.ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                throw new FfmpegException(process.ExitCode, diagnostics.Trim());
            }

            if (requireExact && length != maximumBytes)
            {
                throw new InvalidDataException($"FFmpeg returned {length} bytes; expected exactly {maximumBytes}.");
            }

            return new RawProcessOutput(owner, length, diagnostics);
        }
        catch (OperationCanceledException)
        {
            if (started)
            {
                TerminateProcess(process!);
                await process!.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                await stderr!.ConfigureAwait(false);
            }

            owner.Dispose();
            throw;
        }
        catch
        {
            if (started)
            {
                if (!process!.HasExited)
                {
                    TerminateProcess(process);
                    await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                }

                await stderr!.ConfigureAwait(false);
            }

            owner.Dispose();
            throw;
        }
        finally
        {
            process?.Dispose();
        }
    }

    private async Task RunCheckedAsync(
        IReadOnlyList<string> arguments,
        string outputPath,
        CancellationToken cancellationToken)
    {
        string fullOutputPath = Path.GetFullPath(outputPath);
        string outputDirectory = Path.GetDirectoryName(fullOutputPath)!;
        string temporaryPath = Path.Combine(
            outputDirectory,
            $".{Path.GetFileNameWithoutExtension(fullOutputPath)}.{Guid.NewGuid():N}.part{Path.GetExtension(fullOutputPath)}");
        try
        {
            List<string> command = new(arguments) { temporaryPath };
            ProcessOutput output = await RunProcessAsync(command, cancellationToken).ConfigureAwait(false);
            if (output.ExitCode != 0)
            {
                throw new FfmpegException(output.ExitCode, output.Text.Trim());
            }

            File.Move(temporaryPath, fullOutputPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static ProcessStartInfo CreateStartInfo(
        string executablePath,
        IReadOnlyList<string> arguments,
        bool quiet,
        bool addNoStdin = true)
    {
        ProcessStartInfo startInfo = new(executablePath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        if (addNoStdin)
        {
            startInfo.ArgumentList.Add("-nostdin");
        }
        if (quiet)
        {
            startInfo.ArgumentList.Add("-v");
            startInfo.ArgumentList.Add("error");
        }

        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    private static void StartProcess(Process process)
    {
        try
        {
            if (!process.Start())
            {
                throw new InvalidOperationException($"Could not start executable '{process.StartInfo.FileName}'.");
            }
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            throw new InvalidOperationException($"Could not start executable '{process.StartInfo.FileName}'.", exception);
        }
    }

    private static void TerminateProcess(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) when (process.HasExited)
        {
            return;
        }
    }

    private static string BuildScaleOptions(FfmpegVideoColorSpace colorSpace, FfmpegVideoColorRange colorRange)
    {
        List<string> options = [];
        string? matrix = ColorSpaceName(colorSpace);
        string? range = ColorRangeName(colorRange);
        if (matrix is not null)
        {
            options.Add($"in_color_matrix={matrix}");
        }

        if (range is not null)
        {
            options.Add($"in_range={range}");
        }

        return string.Join(':', options);
    }

    private static string? ColorSpaceName(FfmpegVideoColorSpace colorSpace) => colorSpace switch
    {
        FfmpegVideoColorSpace.Auto => null,
        FfmpegVideoColorSpace.Bt601 => "bt601",
        FfmpegVideoColorSpace.Bt709 => "bt709",
        FfmpegVideoColorSpace.Bt2020 => "bt2020",
        _ => throw new ArgumentOutOfRangeException(nameof(colorSpace))
    };

    private static string? ColorRangeName(FfmpegVideoColorRange colorRange) => colorRange switch
    {
        FfmpegVideoColorRange.Auto => null,
        FfmpegVideoColorRange.Limited => "tv",
        FfmpegVideoColorRange.Full => "pc",
        _ => throw new ArgumentOutOfRangeException(nameof(colorRange))
    };

    private static (long Pts, long Duration) ParseFrameTimestamp(
        string diagnostics,
        long frameIndex,
        FfmpegVideoMetadata metadata)
    {
        foreach (string line in diagnostics.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            Match match = Regex.Match(
                line,
                @"\bn:\s*(?<n>\d+)\s+pts:\s*(?<pts>-?\d+)\s+pts_time:[^\s]+(?:\s+duration:\s*(?<duration>\d+))?");
            if (!match.Success || long.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture) != 0)
            {
                continue;
            }

            long pts = long.Parse(match.Groups["pts"].Value, CultureInfo.InvariantCulture);
            long duration = match.Groups["duration"].Success
                ? long.Parse(match.Groups["duration"].Value, CultureInfo.InvariantCulture)
                : metadata.FrameRate.ConvertFloor(checked(frameIndex + 1), metadata.TimestampRate)
                    - metadata.FrameRate.ConvertFloor(frameIndex, metadata.TimestampRate);
            if (duration > 0)
            {
                return (pts, duration);
            }
        }

        throw new InvalidDataException("FFmpeg did not report a timestamp for the decoded frame.");
    }

    private static FfmpegVideoMetadata ParseVideoMetadata(string output)
    {
        Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
        foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            int separator = line.IndexOf('=', StringComparison.Ordinal);
            if (separator > 0)
            {
                values[line[..separator].Trim()] = line[(separator + 1)..].Trim();
            }
        }

        int width = ParseRequiredInt(values, "width");
        int height = ParseRequiredInt(values, "height");
        if (!TryParseRate(Find(values, "avg_frame_rate"), out FrameRate frameRate)
            && !TryParseRate(Find(values, "r_frame_rate"), out frameRate))
        {
            throw new InvalidDataException("FFprobe did not report a valid video frame rate.");
        }

        string? timeBase = Find(values, "time_base");
        FrameRate timestampRate = timeBase is null
            ? frameRate
            : InvertRate(ParseRate(timeBase, "time_base"));
        long frameCount = long.TryParse(Find(values, "nb_frames"), CultureInfo.InvariantCulture, out long count)
            ? count
            : 0;
        if (frameCount < 0)
        {
            frameCount = 0;
        }

        string pixelFormat = Find(values, "pix_fmt") ?? "unknown";
        return new FfmpegVideoMetadata(
            width,
            height,
            frameRate,
            timestampRate,
            frameCount,
            pixelFormat,
            NormalizeMetadata(Find(values, "color_space")),
            NormalizeMetadata(Find(values, "color_range")),
            NormalizeMetadata(Find(values, "color_transfer")));
    }

    private static FfmpegAudioMetadata ParseAudioMetadata(string output)
    {
        Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
        foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            int separator = line.IndexOf('=', StringComparison.Ordinal);
            if (separator > 0)
            {
                values[line[..separator].Trim()] = line[(separator + 1)..].Trim();
            }
        }

        int sampleRate = ParseRequiredInt(values, "sample_rate");
        int channels = ParseRequiredInt(values, "channels");
        long sampleFrames = 0;
        if (long.TryParse(Find(values, "duration_ts"), CultureInfo.InvariantCulture, out long durationTicks)
            && durationTicks > 0
            && TryParseRate(Find(values, "time_base"), out FrameRate timeBase))
        {
            sampleFrames = InvertRate(timeBase).ConvertFloor(durationTicks, new FrameRate(sampleRate));
        }
        else if (decimal.TryParse(
            Find(values, "duration"),
            NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out decimal durationSeconds)
            && durationSeconds > 0)
        {
            sampleFrames = checked((long)decimal.Floor(durationSeconds * sampleRate));
        }

        return new FfmpegAudioMetadata(
            sampleRate,
            channels,
            Math.Max(0, sampleFrames),
            Find(values, "codec_name") ?? "unknown",
            Find(values, "sample_fmt") ?? "unknown",
            NormalizeMetadata(Find(values, "channel_layout")));
    }

    private static int ParseRequiredInt(IReadOnlyDictionary<string, string> values, string key)
    {
        if (!int.TryParse(Find(values, key), CultureInfo.InvariantCulture, out int value) || value <= 0)
        {
            throw new InvalidDataException($"FFprobe returned invalid video metadata for '{key}'.");
        }

        return value;
    }

    private static FrameRate ParseRate(string? value, string name)
    {
        if (value is null)
        {
            throw new InvalidDataException($"FFprobe did not report '{name}'.");
        }

        string[] parts = value.Split('/');
        if (parts.Length != 2
            || !int.TryParse(parts[0], CultureInfo.InvariantCulture, out int numerator)
            || !int.TryParse(parts[1], CultureInfo.InvariantCulture, out int denominator)
            || numerator <= 0
            || denominator <= 0)
        {
            throw new InvalidDataException($"FFprobe returned invalid '{name}': {value}.");
        }

        return new FrameRate(numerator, denominator);
    }

    private static bool TryParseRate(string? value, out FrameRate rate)
    {
        string[] parts = value?.Split('/') ?? [];
        if (parts.Length == 2
            && int.TryParse(parts[0], CultureInfo.InvariantCulture, out int numerator)
            && int.TryParse(parts[1], CultureInfo.InvariantCulture, out int denominator)
            && numerator > 0
            && denominator > 0)
        {
            rate = new FrameRate(numerator, denominator);
            return true;
        }

        rate = default;
        return false;
    }

    private static FrameRate InvertRate(FrameRate rate) => new(rate.Denominator, rate.Numerator);

    private static string? NormalizeMetadata(string? value) =>
        string.IsNullOrWhiteSpace(value) || string.Equals(value, "unknown", StringComparison.OrdinalIgnoreCase)
            ? null
            : value;

    private static string? Find(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out string? value) ? value : null;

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
    private readonly record struct RawProcessOutput(IMemoryOwner<byte> Owner, int Length, string Diagnostics);
}
