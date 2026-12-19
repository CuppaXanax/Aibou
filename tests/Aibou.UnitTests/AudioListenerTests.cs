using System.Numerics;
using Aibou.Audio;
using Aibou.Audio.Mixing;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class AudioListenerTests
{
    [Fact]
    public void AudioListenerSelector_SelectNearestUsesLowestIndexForTies()
    {
        AudioListener[] listeners =
        [
            new AudioListener(new Vector3(-2.0f, 0.0f, 0.0f), Quaternion.Identity),
            new AudioListener(new Vector3(2.0f, 0.0f, 0.0f), Quaternion.Identity),
        ];

        Assert.Equal(0, AudioListenerSelector.SelectNearest(listeners, Vector3.Zero));
        Assert.Equal(1, AudioListenerSelector.SelectNearest(listeners, new Vector3(2.0f, 0.0f, 0.0f)));
    }

    [Fact]
    public void AudioListenerSelector_TransformsSourceIntoRotatedListenerSpace()
    {
        var listener = new AudioListener(
            new Vector3(10.0f, 2.0f, -3.0f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2.0f));

        Vector3 listenerSpace = AudioListenerSelector.ToListenerSpace(
            in listener,
            listener.Position + Vector3.UnitX);

        Assert.InRange(listenerSpace.X, -1e-5f, 1e-5f);
        Assert.InRange(listenerSpace.Y, -1e-5f, 1e-5f);
        Assert.InRange(listenerSpace.Z, 0.99999f, 1.00001f);
    }

    [Fact]
    public void AudioDevice_SetListenersRejectsEmptyAndOversizedSets()
    {
        using var audio = new NullAudioDevice();

        Assert.Throws<ArgumentException>(() => audio.SetListeners(Array.Empty<AudioListener>()));
        Assert.Throws<ArgumentException>(() => audio.SetListeners(new AudioListener[AudioListenerSelector.MaxListeners + 1]));
    }

    [Fact]
    public void AudioDevice_SetListenersDoesNotAllocate()
    {
        using var audio = new NullAudioDevice();
        AudioListener[] listeners =
        [
            new AudioListener(Vector3.Zero, Quaternion.Identity),
            new AudioListener(new Vector3(10.0f, 0.0f, 0.0f), Quaternion.Identity),
        ];

        AllocationGate.AssertZeroTotalAllocations(() => audio.SetListeners(listeners));
    }

    [Fact]
    public void AudioMixer_SetListenerMatchesSingleListenerSetBitForBit()
    {
        var listener = new AudioListener(
            new Vector3(5.0f, -2.0f, 3.0f),
            Quaternion.CreateFromYawPitchRoll(0.37f, -0.22f, 0.11f));
        float[] samples = new float[1024];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = MathF.Sin(i * 0.07f) * 0.3f;
        }

        var legacyMixer = new AudioMixer();
        var listenerSetMixer = new AudioMixer();
        legacyMixer.SetListener(listener.Position, listener.Rotation);
        listenerSetMixer.SetListeners([listener]);

        AudioMixPlayParams parameters = new(
            Bus: AudioBusId.Sfx,
            Loop: true,
            Spatial: true,
            Position: new Vector3(8.0f, 1.0f, -4.0f));
        legacyMixer.Play(samples, channels: 1, sampleRate: 48000, in parameters);
        listenerSetMixer.Play(samples, channels: 1, sampleRate: 48000, in parameters);
        float[] legacyOutput = new float[512];
        float[] listenerSetOutput = new float[512];

        legacyMixer.MixFrame(legacyOutput, sampleRate: 48000);
        listenerSetMixer.MixFrame(listenerSetOutput, sampleRate: 48000);

        Assert.Equal(legacyOutput, listenerSetOutput);
    }

    [Fact]
    public void AudioMixer_TwoListenersSpatializeSourceFromNearestListener()
    {
        float[] samples = Enumerable.Repeat(0.25f, 256).ToArray();
        var sourceParams = new AudioMixPlayParams(
            Bus: AudioBusId.Sfx,
            Loop: true,
            Spatial: true,
            Position: new Vector3(9.5f, 0.0f, 0.0f),
            MinDistance: 1.0f,
            MaxDistance: 10.0f);
        var oneListenerMixer = new AudioMixer();
        oneListenerMixer.SetListener(Vector3.Zero, Quaternion.Identity);
        oneListenerMixer.Play(samples, channels: 1, sampleRate: 48000, in sourceParams);
        float[] oneListenerOutput = Mix(oneListenerMixer);

        var twoListenerMixer = new AudioMixer();
        AudioListener[] listeners =
        [
            new AudioListener(Vector3.Zero, Quaternion.Identity),
            new AudioListener(new Vector3(10.0f, 0.0f, 0.0f), Quaternion.Identity),
        ];
        twoListenerMixer.SetListeners(listeners);
        twoListenerMixer.Play(samples, channels: 1, sampleRate: 48000, in sourceParams);
        float[] twoListenerOutput = Mix(twoListenerMixer);

        Assert.True(twoListenerOutput[0] > twoListenerOutput[1]);
        Assert.True(Peak(twoListenerOutput) > Peak(oneListenerOutput) * 10.0f);
    }

    [Fact]
    public void AudioMixer_SpatialVoicesRetainListenerUntilAnotherIsMoreThanHalfMeterCloser()
    {
        float[] samples = Enumerable.Repeat(0.25f, 256).ToArray();
        var mixer = new AudioMixer();
        AudioListener[] listeners =
        [
            new AudioListener(Vector3.Zero, Quaternion.Identity),
            new AudioListener(new Vector3(10.0f, 0.0f, 0.0f), Quaternion.Identity),
        ];
        mixer.SetListeners(listeners);
        AudioMixPlayParams parameters = new(
            Bus: AudioBusId.Sfx,
            Loop: true,
            Spatial: true,
            Position: new Vector3(4.8f, 0.0f, 0.0f),
            MinDistance: 100.0f,
            MaxDistance: 101.0f);
        VoiceHandle voice = mixer.Play(samples, channels: 1, sampleRate: 48000, in parameters);

        float[] output = Mix(mixer);
        Assert.True(output[1] > output[0]);

        mixer.SetVoicePosition(voice, new Vector3(5.1f, 0.0f, 0.0f));
        output = Mix(mixer);
        Assert.True(output[1] > output[0]);

        mixer.SetVoicePosition(voice, new Vector3(5.4f, 0.0f, 0.0f));
        output = Mix(mixer);
        Assert.True(output[0] > output[1]);
    }

    [Fact]
    public void AudioMixer_ListenerMovementReevaluatesActiveSpatialVoices()
    {
        float[] samples = Enumerable.Repeat(0.25f, 256).ToArray();
        var mixer = new AudioMixer();
        AudioListener[] listeners =
        [
            new AudioListener(Vector3.Zero, Quaternion.Identity),
            new AudioListener(new Vector3(10.0f, 0.0f, 0.0f), Quaternion.Identity),
        ];
        mixer.SetListeners(listeners);
        AudioMixPlayParams parameters = new(
            Bus: AudioBusId.Sfx,
            Loop: true,
            Spatial: true,
            Position: new Vector3(9.0f, 0.0f, 0.0f),
            MinDistance: 100.0f,
            MaxDistance: 101.0f);
        mixer.Play(samples, channels: 1, sampleRate: 48000, in parameters);

        float[] output = Mix(mixer);
        Assert.True(output[0] > output[1]);

        listeners[1] = new AudioListener(new Vector3(30.0f, 0.0f, 0.0f), Quaternion.Identity);
        mixer.SetListeners(listeners);
        output = Mix(mixer);
        Assert.True(output[1] > output[0]);
    }

    private static float[] Mix(AudioMixer mixer)
    {
        float[] output = new float[2];
        mixer.MixFrame(output, sampleRate: 48000);
        return output;
    }

    private static float Peak(ReadOnlySpan<float> samples)
    {
        float peak = 0.0f;
        for (int i = 0; i < samples.Length; i++)
        {
            peak = MathF.Max(peak, MathF.Abs(samples[i]));
        }

        return peak;
    }
}
