using System.Buffers.Binary;
using System.Numerics;
using Aibou.Audio;
using Aibou.Audio.Dialogue;
using Aibou.Audio.Dsp;
using Aibou.Audio.Mixing;
using Aibou.Audio.Music;
using Aibou.Audio.Spatial;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class AudioEngineAdvancedTests
{
    private const int SampleRate = 48000;

    [Fact]
    public void BiquadFilterEffect_LowPass_AttenuatesHighFrequencyWhilePassingLowFrequency()
    {
        const int frames = 4096;
        float[] lowBuf = GenerateInterleavedStereoSine(frames, SampleRate, frequencyHz: 200.0f, amplitude: 0.5f);
        float[] highBuf = GenerateInterleavedStereoSine(frames, SampleRate, frequencyHz: 8000.0f, amplitude: 0.5f);

        float lowInputRms = ComputeRms(lowBuf.AsSpan(frames)); // steady-state second half
        float highInputRms = ComputeRms(highBuf.AsSpan(frames));

        var filter = new BiquadFilterEffect(BiquadFilterMode.LowPass, cutoffHz: 1000.0f, q: 0.70710678f);
        filter.Process(lowBuf, SampleRate);
        float lowOutputRms = ComputeRms(lowBuf.AsSpan(frames));

        filter.Reset();
        filter.Process(highBuf, SampleRate);
        float highOutputRms = ComputeRms(highBuf.AsSpan(frames));

        Assert.True(lowOutputRms > lowInputRms * 0.90f, $"Expected 200 Hz sine to pass low-pass filter (in={lowInputRms:F4}, out={lowOutputRms:F4}).");
        Assert.True(highOutputRms < highInputRms * 0.05f, $"Expected 8000 Hz sine to be strongly attenuated (in={highInputRms:F4}, out={highOutputRms:F4}).");
    }

    [Fact]
    public void SchroederReverbEffect_ProducesAudibleReverbTailAfterImpulse()
    {
        SchroederReverbEffect reverb = SchroederReverbEffect.CreateCathedral();

        float[] block = new float[2048 * 2];
        block[0] = 1.0f;
        block[1] = 1.0f;
        reverb.Process(block, SampleRate);

        float tailEnergy = 0.0f;
        for (int b = 0; b < 4; b++)
        {
            Array.Clear(block);
            reverb.Process(block, SampleRate);
            tailEnergy = MathF.Max(tailEnergy, ComputeRms(block));
        }

        Assert.True(tailEnergy > 1e-4f, $"Expected audible cathedral reverb tail after impulse, got RMS {tailEnergy:E3}.");
    }

    [Fact]
    public void StereoDelayEffect_ProducesEchoAtExactDelayOffset()
    {
        const int delayFrames = 240; // 5 ms at 48 kHz
        var delay = new StereoDelayEffect(
            delaySeconds: delayFrames / (float)SampleRate,
            feedback: 0.5f,
            wetMix: 0.5f,
            pingPong: false);

        float[] buffer = new float[1024 * 2];
        buffer[0] = 1.0f;
        buffer[1] = 1.0f;

        delay.Process(buffer, SampleRate);

        // Dry impulse at frame 0 (0.5), zero before delayFrames, echo at frame delayFrames (0.5), second echo at 2*delayFrames (0.25)
        Assert.InRange(buffer[0], 0.499f, 0.501f);
        Assert.Equal(0.0f, buffer[(delayFrames - 1) * 2]);
        Assert.InRange(buffer[delayFrames * 2], 0.499f, 0.501f);
        Assert.InRange(buffer[(delayFrames * 2) * 2], 0.249f, 0.251f);
    }

    [Fact]
    public void DynamicsCompressorEffect_ReducesPeakToRmsRatioAboveThreshold()
    {
        const int frames = 8192;
        // Realistic amplitude-modulated signal alternating smoothly between quiet (-20 dB) and loud (-0.5 dB)
        float[] input = new float[frames * 2];
        for (int i = 0; i < frames; i++)
        {
            float t = i / (float)SampleRate;
            float mod = MathF.Pow(0.5f + 0.5f * MathF.Sin(2.0f * MathF.PI * 6.0f * t), 4.0f);
            float amp = 0.10f + 0.85f * mod;
            float s = MathF.Sin(2.0f * MathF.PI * 440.0f * t) * amp;
            input[i * 2] = s;
            input[i * 2 + 1] = s;
        }

        int halfStart = frames;
        float crestBefore = ComputePeak(input.AsSpan(halfStart)) / ComputeRms(input.AsSpan(halfStart));

        var compressor = new DynamicsCompressorEffect(
            thresholdDb: -18.0f,
            ratio: 8.0f,
            attackSeconds: 0.001f,
            releaseSeconds: 0.02f,
            makeupGainDb: 0.0f);

        compressor.Process(input, SampleRate);

        float crestAfter = ComputePeak(input.AsSpan(halfStart)) / ComputeRms(input.AsSpan(halfStart));
        Assert.True(compressor.CurrentGainReductionDb > 0.0f);
        Assert.True(crestAfter < crestBefore, $"Expected compressor to reduce peak-to-RMS ratio (before={crestBefore:F3}, after={crestAfter:F3}).");
    }

    [Fact]
    public void AudioMixer_BusHierarchyMuteSoloSidechainDuckingAndMasterLimiter()
    {
        var mixer = new AudioMixer(maxVoices: 16);
        mixer.AddDuckingRule(new AudioDuckingRule(
            SourceBus: AudioBusId.Voice,
            TargetBus: AudioBusId.Music,
            DuckGain: 0.2f,
            ThresholdLinear: 0.05f,
            AttackSeconds: 0.01f,
            ReleaseSeconds: 0.03f));

        float[] musicTone = GenerateMonoSine(frames: 4096, SampleRate, frequencyHz: 220.0f, amplitude: 0.5f);
        float[] voiceTone = GenerateMonoSine(frames: 4096, SampleRate, frequencyHz: 660.0f, amplitude: 0.6f);

        var musicParams = new AudioMixPlayParams(Bus: AudioBusId.Music, Loop: true, Volume: 1.0f);
        VoiceHandle musicVoice = mixer.Play(musicTone, channels: 1, SampleRate, in musicParams);
        Assert.True(mixer.IsVoiceActive(musicVoice));

        float[] mixBuf = new float[512 * 2];

        // Baseline music level without voice active
        mixer.MixFrame(mixBuf, SampleRate);
        float baselineMusicRms = ComputeRms(mixBuf);
        Assert.True(baselineMusicRms > 0.25f);
        Assert.InRange(mixer.GetBus(AudioBusId.Music).CurrentDuckGain, 0.99f, 1.0f);

        // Trigger dialogue on Voice bus -> Music bus should duck measurably
        var voiceParams = new AudioMixPlayParams(Bus: AudioBusId.Voice, Loop: true, Volume: 1.0f);
        VoiceHandle voiceHandle = mixer.Play(voiceTone, channels: 1, SampleRate, in voiceParams);
        for (int i = 0; i < 8; i++)
        {
            mixer.MixFrame(mixBuf, SampleRate);
        }

        float duckedGain = mixer.GetBus(AudioBusId.Music).CurrentDuckGain;
        Assert.True(duckedGain < 0.35f, $"Expected Music bus to duck below 0.35 when Voice is active, got {duckedGain:F3}.");

        // Stop voice -> Music duck gain should recover back toward 1.0
        mixer.Stop(voiceHandle);
        for (int i = 0; i < 20; i++)
        {
            mixer.MixFrame(mixBuf, SampleRate);
        }

        float recoveredGain = mixer.GetBus(AudioBusId.Music).CurrentDuckGain;
        Assert.True(recoveredGain > 0.85f, $"Expected Music bus to recover above 0.85 after Voice stops, got {recoveredGain:F3}.");

        // Mute & Solo checks
        mixer.GetBus(AudioBusId.Music).Muted = true;
        mixer.MixFrame(mixBuf, SampleRate);
        Assert.Equal(0.0f, ComputePeak(mixBuf));
        mixer.GetBus(AudioBusId.Music).Muted = false;

        mixer.GetBus(AudioBusId.Sfx).Solo = true;
        mixer.MixFrame(mixBuf, SampleRate);
        Assert.Equal(0.0f, ComputePeak(mixBuf));
        mixer.GetBus(AudioBusId.Sfx).Solo = false;

        // 10x overdrive -> Master soft-clipping brickwall limiter must keep all samples strictly within [-1, 1]
        mixer.StopAll();
        float[] hotTone = GenerateMonoSine(frames: 1024, SampleRate, frequencyHz: 440.0f, amplitude: 1.0f);
        var overdriveParams = new AudioMixPlayParams(Bus: AudioBusId.Sfx, Loop: true, Volume: 4.0f);
        for (int i = 0; i < 4; i++)
        {
            mixer.Play(hotTone, channels: 1, SampleRate, in overdriveParams);
        }

        mixer.MixFrame(mixBuf, SampleRate);
        float limitedPeak = ComputePeak(mixBuf);
        Assert.True(limitedPeak > 0.95f && limitedPeak <= 1.0f, $"Expected soft-clipped peak in (0.95, 1.0], got {limitedPeak:F6}.");
    }

    [Fact]
    public void AudioMixer_VoicePriorityStealing_CriticalVoiceSurvivesPoolFlood()
    {
        var mixer = new AudioMixer(maxVoices: 4);
        float[] clip = GenerateMonoSine(frames: 1024, SampleRate, frequencyHz: 330.0f, amplitude: 0.25f);

        var criticalParams = new AudioMixPlayParams(Bus: AudioBusId.Voice, Priority: AudioVoicePriority.Critical, Loop: true);
        VoiceHandle criticalVoice = mixer.Play(clip, channels: 1, SampleRate, in criticalParams);

        var lowParams = new AudioMixPlayParams(Bus: AudioBusId.Sfx, Priority: AudioVoicePriority.Low, Loop: true);
        var normalParams = new AudioMixPlayParams(Bus: AudioBusId.Sfx, Priority: AudioVoicePriority.Normal, Loop: true);

        for (int i = 0; i < 12; i++)
        {
            AudioMixPlayParams p = (i % 2 == 0) ? lowParams : normalParams;
            VoiceHandle v = mixer.Play(clip, channels: 1, SampleRate, in p);
            Assert.True(v.IsValid);
        }

        Assert.True(mixer.IsVoiceActive(criticalVoice), "Critical voice must survive when pool is flooded with Low/Normal voices.");
        Assert.Equal(4, mixer.ActiveVoiceCount);
        Assert.True(mixer.StolenVoiceCount >= 9);
    }

    [Fact]
    public void SpatialAudioCalculator_PanningDopplerAndOcclusion()
    {
        Vector3 listenerPos = Vector3.Zero;
        Quaternion listenerRot = Quaternion.Identity; // RH Y-up: -Z forward, +X right

        SpatialAudioResult rightSource = SpatialAudioCalculator.Compute(
            listenerPos, listenerRot, Vector3.Zero,
            sourcePosition: new Vector3(10.0f, 0.0f, 0.0f),
            sourceVelocity: Vector3.Zero,
            minDistance: 1.0f, maxDistance: 50.0f,
            attenuationModel: AudioAttenuationModel.Linear);

        SpatialAudioResult leftSource = SpatialAudioCalculator.Compute(
            listenerPos, listenerRot, Vector3.Zero,
            sourcePosition: new Vector3(-10.0f, 0.0f, 0.0f),
            sourceVelocity: Vector3.Zero,
            minDistance: 1.0f, maxDistance: 50.0f,
            attenuationModel: AudioAttenuationModel.Linear);

        Assert.True(rightSource.RightGain > rightSource.LeftGain * 10.0f);
        Assert.True(leftSource.LeftGain > leftSource.RightGain * 10.0f);

        SpatialAudioResult approaching = SpatialAudioCalculator.Compute(
            listenerPos, listenerRot, Vector3.Zero,
            sourcePosition: new Vector3(0.0f, 0.0f, -10.0f),
            sourceVelocity: new Vector3(0.0f, 0.0f, 34.3f)); // moving toward listener (+Z)

        SpatialAudioResult receding = SpatialAudioCalculator.Compute(
            listenerPos, listenerRot, Vector3.Zero,
            sourcePosition: new Vector3(0.0f, 0.0f, -10.0f),
            sourceVelocity: new Vector3(0.0f, 0.0f, -34.3f)); // moving away from listener (-Z)

        Assert.True(approaching.DopplerPitchScale > 1.05f, $"Expected approaching Doppler pitch > 1.05, got {approaching.DopplerPitchScale:F4}.");
        Assert.True(receding.DopplerPitchScale < 0.95f, $"Expected receding Doppler pitch < 0.95, got {receding.DopplerPitchScale:F4}.");

        SpatialAudioResult clear = SpatialAudioCalculator.Compute(
            listenerPos, listenerRot, Vector3.Zero,
            sourcePosition: new Vector3(0.0f, 0.0f, -5.0f),
            sourceVelocity: Vector3.Zero,
            occlusion: 0.0f);

        SpatialAudioResult occluded = SpatialAudioCalculator.Compute(
            listenerPos, listenerRot, Vector3.Zero,
            sourcePosition: new Vector3(0.0f, 0.0f, -5.0f),
            sourceVelocity: Vector3.Zero,
            occlusion: 0.8f);

        Assert.True(occluded.OcclusionCutoffHz < clear.OcclusionCutoffHz * 0.15f);
    }

    [Fact]
    public void DialogueManagerAndVoiceEnvelopeFollower_QueueInterruptAndLipSync()
    {
        using var device = new NullAudioDevice(maxVoices: 8);
        SoundHandle soundA = device.LoadPcmSound(Wav16PcmDecoder.Decode(Wav16PcmDecoder.CreateSilentWav(48000, 1, 512)));
        SoundHandle soundB = device.LoadPcmSound(Wav16PcmDecoder.Decode(Wav16PcmDecoder.CreateSilentWav(48000, 1, 512)));
        SoundHandle soundUrgent = device.LoadPcmSound(Wav16PcmDecoder.Decode(Wav16PcmDecoder.CreateSilentWav(48000, 1, 512)));

        var manager = new DialogueManager(device);
        var cueA = new DialogueCue("line_a", soundA, Priority: 1, DialogueInterruptPolicy.Queue, DurationSeconds: 0.5f);
        var cueB = new DialogueCue("line_b", soundB, Priority: 1, DialogueInterruptPolicy.Queue, DurationSeconds: 0.5f);
        var cueUrgent = new DialogueCue("line_urgent", soundUrgent, Priority: 10, DialogueInterruptPolicy.InterruptAll, DurationSeconds: 0.25f);

        Assert.True(manager.Enqueue(in cueA));
        Assert.True(manager.Enqueue(in cueB));
        Assert.True(manager.IsSpeaking);
        Assert.Equal("line_a", manager.ActiveLineId);
        Assert.Equal(1, manager.QueuedCount);

        // Feed speech audio -> mouth opens
        float[] speech = GenerateMonoSine(frames: 1024, SampleRate, frequencyHz: 300.0f, amplitude: 0.5f);
        for (int i = 0; i < 6; i++)
        {
            manager.Update(deltaSeconds: 1024.0f / SampleRate, voiceAudioSamples: speech, sampleRate: SampleRate);
        }

        float openDuringSpeech = manager.CurrentMouthOpen;
        Assert.True(openDuringSpeech > 0.5f, $"Expected MouthOpen > 0.5 during speech, got {openDuringSpeech:F3}.");

        // InterruptAll immediately preempts line_a
        Assert.True(manager.Enqueue(in cueUrgent));
        Assert.Equal("line_urgent", manager.ActiveLineId);

        // Advance past line_urgent duration -> promotes queued line_b
        manager.Update(deltaSeconds: 0.30f);
        Assert.Equal("line_b", manager.ActiveLineId);
        Assert.Equal(0, manager.QueuedCount);

        // Finish line_b and feed silence -> mouth closes back toward 0
        manager.Update(deltaSeconds: 0.60f);
        Assert.False(manager.IsSpeaking);
        for (int i = 0; i < 15; i++)
        {
            manager.Update(deltaSeconds: 0.05f);
        }

        Assert.True(manager.CurrentMouthOpen < 0.05f, $"Expected MouthOpen to decay near 0 on silence, got {manager.CurrentMouthOpen:F3}.");
    }

    [Fact]
    public void PcmStreamSourceAndMusicClock_ChunkedStreamingSeekingAndSampleAccurateBeats()
    {
        // Build a 16-bit PCM stereo stream with known ascending values
        const int totalFrames = 100;
        const int channels = 2;
        byte[] pcm16 = new byte[totalFrames * channels * sizeof(short)];
        for (int f = 0; f < totalFrames; f++)
        {
            short valL = (short)(f * 100);
            short valR = (short)(-f * 100);
            BinaryPrimitives.WriteInt16LittleEndian(pcm16.AsSpan((f * 2) * 2, 2), valL);
            BinaryPrimitives.WriteInt16LittleEndian(pcm16.AsSpan((f * 2 + 1) * 2, 2), valR);
        }

        var stream = new PcmStreamSource(pcm16, SampleRate, channels, loop: false);
        float[] chunk = new float[40 * channels];

        int read1 = stream.ReadInterleavedFloat(chunk);
        Assert.Equal(40, read1);
        Assert.Equal(40, stream.PositionFrames);
        Assert.InRange(chunk[2], (100.0f / 32768.0f) - 1e-5f, (100.0f / 32768.0f) + 1e-5f);

        stream.Seek(90);
        Assert.Equal(90, stream.PositionFrames);
        int read2 = stream.ReadInterleavedFloat(chunk);
        Assert.Equal(10, read2); // Remaining 10 frames before EOF
        Assert.Equal(100, stream.PositionFrames);

        // Enable looping and read across wrap boundary
        stream.Loop = true;
        int read3 = stream.ReadInterleavedFloat(chunk);
        Assert.Equal(40, read3);
        Assert.Equal(40, stream.PositionFrames);

        // MusicClock at 120 BPM / 48 kHz => exactly 24,000 samples per beat, 96,000 samples per 4/4 bar
        var clock = new MusicClock(sampleRate: 48000, bpm: 120.0, beatsPerBar: 4);
        int beatsFired = 0;
        int barsFired = 0;
        long lastBeat = -1;
        long lastBar = -1;
        clock.OnBeat += b =>
        {
            beatsFired++;
            lastBeat = b;
        };
        clock.OnBar += bar =>
        {
            barsFired++;
            lastBar = bar;
        };

        clock.AdvanceSamples(12000); // Halfway through beat 0
        Assert.Equal(0, clock.CurrentBeat);
        Assert.Equal(0, clock.CurrentBar);
        Assert.InRange(clock.BeatPhase, 0.499999, 0.500001);
        Assert.InRange(clock.TimeToNextBeatSeconds, 0.249999, 0.250001);
        Assert.Equal(0, beatsFired);

        clock.AdvanceSamples(12000); // Exactly beat 1
        Assert.Equal(1, clock.CurrentBeat);
        Assert.Equal(0, clock.CurrentBar);
        Assert.InRange(clock.BeatPhase, 0.0, 1e-9);
        Assert.Equal(1, beatsFired);
        Assert.Equal(1, lastBeat);
        Assert.Equal(0, barsFired);

        clock.AdvanceSamples(72000); // 3 more beats => exactly bar 1 (beat 4)
        Assert.Equal(4, clock.CurrentBeat);
        Assert.Equal(1, clock.CurrentBar);
        Assert.Equal(4, beatsFired);
        Assert.Equal(1, barsFired);
        Assert.Equal(1, lastBar);
    }

    [Fact]
    public void FullAudioPipeline_SteadyStateMixFrameDspDuckingEnvelopeAndClock_AllocatesZeroBytes()
    {
        var mixer = new AudioMixer(maxVoices: 16);
        mixer.GetBus(AudioBusId.Sfx).AddEffect(SchroederReverbEffect.CreateSmallRoom());
        mixer.GetBus(AudioBusId.Music).AddEffect(new BiquadFilterEffect(BiquadFilterMode.LowPass, cutoffHz: 4000.0f));
        mixer.MasterBus.AddEffect(new DynamicsCompressorEffect(thresholdDb: -10.0f, ratio: 4.0f));
        mixer.AddDuckingRule(new AudioDuckingRule(AudioBusId.Voice, AudioBusId.Music, DuckGain: 0.3f, ThresholdLinear: 0.02f));

        float[] sfxClip = GenerateMonoSine(frames: 512, SampleRate, frequencyHz: 440.0f, amplitude: 0.4f);
        float[] musicClip = GenerateMonoSine(frames: 512, SampleRate, frequencyHz: 220.0f, amplitude: 0.3f);
        float[] voiceClip = GenerateMonoSine(frames: 512, SampleRate, frequencyHz: 330.0f, amplitude: 0.5f);

        var sfxParams = new AudioMixPlayParams(
            Bus: AudioBusId.Sfx,
            Loop: true,
            Spatial: true,
            Position: new Vector3(4.0f, 0.0f, -3.0f),
            Velocity: new Vector3(-2.0f, 0.0f, 1.0f),
            Occlusion: 0.3f);
        var musicParams = new AudioMixPlayParams(Bus: AudioBusId.Music, Loop: true, Volume: 0.6f);
        var voiceParams = new AudioMixPlayParams(Bus: AudioBusId.Voice, Priority: AudioVoicePriority.Critical, Loop: true, Volume: 0.8f);

        mixer.Play(sfxClip, channels: 1, SampleRate, in sfxParams);
        mixer.Play(musicClip, channels: 1, SampleRate, in musicParams);
        mixer.Play(voiceClip, channels: 1, SampleRate, in voiceParams);

        var envelope = new VoiceEnvelopeFollower();
        var clock = new MusicClock(sampleRate: SampleRate, bpm: 120.0, beatsPerBar: 4);
        long beatCount = 0;
        clock.OnBeat += _ => beatCount++;

        float[] mixBuffer = new float[256 * 2];

        AllocationGate.AssertZeroAllocation(() =>
        {
            mixer.MixFrame(mixBuffer, SampleRate);
            envelope.Process(mixBuffer, SampleRate);
            clock.AdvanceSamples(256);
        });

        Assert.True(beatCount > 0);
    }

    private static float[] GenerateMonoSine(int frames, int sampleRate, float frequencyHz, float amplitude)
    {
        float[] data = new float[frames];
        float omega = 2.0f * MathF.PI * frequencyHz / sampleRate;
        for (int i = 0; i < frames; i++)
        {
            data[i] = MathF.Sin(omega * i) * amplitude;
        }

        return data;
    }

    private static float[] GenerateInterleavedStereoSine(int frames, int sampleRate, float frequencyHz, float amplitude)
    {
        float[] data = new float[frames * 2];
        float omega = 2.0f * MathF.PI * frequencyHz / sampleRate;
        for (int i = 0; i < frames; i++)
        {
            float sample = MathF.Sin(omega * i) * amplitude;
            data[i * 2] = sample;
            data[i * 2 + 1] = sample;
        }

        return data;
    }

    private static float ComputeRms(ReadOnlySpan<float> samples)
    {
        double sumSq = 0.0;
        for (int i = 0; i < samples.Length; i++)
        {
            sumSq += samples[i] * samples[i];
        }

        return MathF.Sqrt((float)(sumSq / samples.Length));
    }

    private static float ComputePeak(ReadOnlySpan<float> samples)
    {
        float peak = 0.0f;
        for (int i = 0; i < samples.Length; i++)
        {
            float abs = MathF.Abs(samples[i]);
            if (abs > peak)
            {
                peak = abs;
            }
        }

        return peak;
    }
}
