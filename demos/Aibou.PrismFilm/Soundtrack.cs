using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using Aibou.Audio;

namespace PrismFilm;

internal static class Soundtrack
{
    private const int FramesPerSecond = 24;
    private const int DurationFrames = 30 * FramesPerSecond;
    private const int SampleRate = 48_000;
    private const int SamplesPerVideoFrame = SampleRate / FramesPerSecond;
    private const double Tau = Math.PI * 2.0;

    private static readonly object SpeechLock = new();
    private static SpeechClip[]? _speechClips;

    private static readonly double[][] Chords =
    [
        [110.00, 164.81, 220.00],
        [87.31, 130.81, 174.61],
        [65.41, 98.00, 130.81],
        [98.00, 146.83, 196.00],
        [110.00, 164.81, 220.00],
    ];

    private static readonly Chime[] Chimes =
    [
        new(4.25, 1174.66, -0.48),
        new(8.40, 1567.98, 0.34),
        new(15.10, 1318.51, -0.22),
        new(24.30, 1760.00, 0.48),
        new(28.15, 1174.66, 0.00),
    ];

    internal static void Write(string wavPath, int firstFrame, int frameCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(wavPath);
        ArgumentOutOfRangeException.ThrowIfNegative(firstFrame);
        ArgumentOutOfRangeException.ThrowIfNegative(frameCount);
        if (firstFrame > DurationFrames - frameCount)
        {
            throw new ArgumentOutOfRangeException(nameof(frameCount), "The requested range must fit within the 30-second soundtrack.");
        }

        string fullPath = Path.GetFullPath(wavPath);
        string? outputDirectory = Path.GetDirectoryName(fullPath);
        if (outputDirectory is not null)
        {
            Directory.CreateDirectory(outputDirectory);
        }

        int sampleFrameCount = frameCount * SamplesPerVideoFrame;
        long firstSample = (long)firstFrame * SamplesPerVideoFrame;
        var wav = Wav16PcmDecoder.CreateSilentWav(SampleRate, channels: 2, sampleFrames: sampleFrameCount);
        Span<byte> pcm = wav.AsSpan(44);
        if (frameCount > 0)
        {
            SpeechClip[] speechClips = GetSpeechClips(fullPath);

            for (int localSample = 0; localSample < sampleFrameCount; localSample++)
            {
                long absoluteSample = firstSample + localSample;
                double time = absoluteSample / (double)SampleRate;
                double fade = SmoothStep(0.0, 0.8, time) * (1.0 - SmoothStep(28.8, 30.0, time));
                float bed = (float)(GetMusic(time) * fade);
                GetChime(time, out float chimeLeft, out float chimeRight);

                float left = bed * 0.78f + chimeLeft;
                float right = bed * 0.78f + chimeRight;
                foreach (SpeechClip clip in speechClips)
                {
                    long clipSample = absoluteSample - clip.FirstSample;
                    if (clipSample < 0 || clipSample >= clip.SampleFrameCount)
                    {
                        continue;
                    }

                    int sampleIndex = (int)clipSample * 2;
                    left += clip.Samples[sampleIndex] * 0.76f;
                    right += clip.Samples[sampleIndex + 1] * 0.76f;
                }

                int outputOffset = localSample * 4;
                BinaryPrimitives.WriteInt16LittleEndian(pcm.Slice(outputOffset, 2), ToPcm16(left));
                BinaryPrimitives.WriteInt16LittleEndian(pcm.Slice(outputOffset + 2, 2), ToPcm16(right));
            }
        }

        File.WriteAllBytes(fullPath, wav);
    }

    private static double GetMusic(double time)
    {
        int section = Math.Min((int)(time / 6.0), Chords.Length - 1);
        double sectionTime = time - section * 6.0;
        double crossfade = section == 0 ? 1.0 : SmoothStep(0.0, 0.7, sectionTime);

        double chord = GetChordTone(Chords[section], time);
        if (section > 0)
        {
            chord = Lerp(GetChordTone(Chords[section - 1], time), chord, crossfade);
        }

        int beat = (int)(time / 0.75);
        double beatTime = time - beat * 0.75;
        double[] currentChord = Chords[section];
        double pluckFrequency = currentChord[(beat + section) % currentChord.Length] * 4.0;
        double pluckEnvelope = Math.Exp(-beatTime * 14.0);
        double pluck = beatTime < 0.30
            ? (Math.Sin(Tau * pluckFrequency * beatTime) + 0.20 * Math.Sin(Tau * pluckFrequency * 2.01 * beatTime)) * pluckEnvelope * 0.018
            : 0.0;

        double swell = 0.88 + 0.12 * Math.Sin(Tau * time / 8.0);
        return (chord + pluck) * swell;
    }

    private static double GetChordTone(double[] chord, double time)
    {
        double bass = Math.Sin(Tau * chord[0] * time) * 0.018
            + Math.Sin(Tau * chord[0] * 2.0 * time) * 0.006;
        double pad = (Math.Sin(Tau * chord[0] * 2.0 * time)
            + Math.Sin(Tau * chord[1] * 2.0 * time + 0.4)
            + Math.Sin(Tau * chord[2] * 2.0 * time + 0.8)) * 0.006;
        return bass + pad;
    }

    private static void GetChime(double time, out float left, out float right)
    {
        double leftValue = 0.0;
        double rightValue = 0.0;
        foreach (Chime chime in Chimes)
        {
            double elapsed = time - chime.Time;
            if (elapsed is < 0.0 or > 3.2)
            {
                continue;
            }

            double envelope = (1.0 - Math.Exp(-elapsed * 45.0)) * Math.Exp(-elapsed * 2.4);
            double tone = (Math.Sin(Tau * chime.Frequency * elapsed)
                + 0.24 * Math.Sin(Tau * chime.Frequency * 2.76 * elapsed)) * envelope * 0.034;
            double panLeft = Math.Sqrt((1.0 - chime.Pan) * 0.5);
            double panRight = Math.Sqrt((1.0 + chime.Pan) * 0.5);
            leftValue += tone * panLeft;
            rightValue += tone * panRight;
        }

        left = (float)leftValue;
        right = (float)rightValue;
    }

    private static SpeechClip[] GetSpeechClips(string wavPath)
    {
        lock (SpeechLock)
        {
            if (_speechClips is not null)
            {
                return _speechClips;
            }

            string outputDirectory = Path.GetDirectoryName(Path.GetFullPath(wavPath))!;
            var dialogue = new (int FirstFrame, string Text)[]
            {
                (3 * FramesPerSecond, "Little light, are you lost?"),
                (11 * FramesPerSecond, "No. I'm finding my way."),
                (20 * FramesPerSecond, "Then I'll walk with you."),
            };
            var clips = new SpeechClip[dialogue.Length];

            for (int i = 0; i < dialogue.Length; i++)
            {
                string speechPath = Path.Combine(outputDirectory, $".prismfilm-speech-{Guid.NewGuid():N}.wav");
                try
                {
                    SynthesizeSpeech(dialogue[i].Text, speechPath);
                    Wav16PcmData decoded = Wav16PcmDecoder.Decode(File.ReadAllBytes(speechPath));
                    if (decoded.SampleRate != SampleRate || decoded.Channels != 2)
                    {
                        throw new InvalidDataException("Windows SAPI did not produce 48 kHz stereo speech audio.");
                    }

                    clips[i] = new SpeechClip(
                        (long)dialogue[i].FirstFrame * SamplesPerVideoFrame,
                        decoded.ToInterleavedFloat32(),
                        decoded.SampleFrameCount);
                }
                finally
                {
                    if (File.Exists(speechPath))
                    {
                        File.Delete(speechPath);
                    }
                }
            }

            _speechClips = clips;
            return clips;
        }
    }

    private static void SynthesizeSpeech(string text, string wavPath)
    {
        string powerShellPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            "WindowsPowerShell",
            "v1.0",
            "powershell.exe");
        if (!File.Exists(powerShellPath))
        {
            throw new PlatformNotSupportedException("Windows PowerShell is required to synthesize PrismFilm dialogue.");
        }

        string script = $$"""
            Add-Type -AssemblyName System.Speech
            $synth = New-Object System.Speech.Synthesis.SpeechSynthesizer
            try {
                $format = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo(48000, [System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen, [System.Speech.AudioFormat.AudioChannel]::Stereo)
                $synth.SetOutputToWaveFile({{QuotePowerShell(wavPath)}}, $format)
                $synth.Volume = 78
                $synth.Speak({{QuotePowerShell(text)}})
            }
            finally {
                if ($null -ne $synth) { $synth.Dispose() }
            }
            """;
        string encodedScript = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));

        var startInfo = new ProcessStartInfo
        {
            FileName = powerShellPath,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("-NoLogo");
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-EncodedCommand");
        startInfo.ArgumentList.Add(encodedScript);

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Could not start Windows PowerShell for dialogue synthesis.");
        Task<string> standardOutputTask = process.StandardOutput.ReadToEndAsync();
        Task<string> standardErrorTask = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        string standardOutput = standardOutputTask.GetAwaiter().GetResult();
        string standardError = standardErrorTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            string detail = string.IsNullOrWhiteSpace(standardError) ? standardOutput : standardError;
            throw new InvalidOperationException($"Windows SAPI dialogue synthesis failed: {detail.Trim()}");
        }
    }

    private static string QuotePowerShell(string value) => $"'{value.Replace("'", "''")}'";

    private static double SmoothStep(double edge0, double edge1, double value)
    {
        double x = Math.Clamp((value - edge0) / (edge1 - edge0), 0.0, 1.0);
        return x * x * (3.0 - 2.0 * x);
    }

    private static double Lerp(double from, double to, double amount) => from + (to - from) * amount;

    private static short ToPcm16(float value) =>
        (short)Math.Round(Math.Clamp(value, -0.98f, 0.98f) * short.MaxValue);

    private readonly record struct Chime(double Time, double Frequency, double Pan);

    private sealed record SpeechClip(long FirstSample, float[] Samples, int SampleFrameCount);
}
