using System.Numerics;
using Aibou.Core.Hosting;

namespace Aibou.Audio;

/// <summary>
/// Provides a headless, deterministic <see cref="IAudioDevice"/> implementation for automated testing and environments without audio output hardware.
/// </summary>
public sealed class NullAudioDevice : IAudioDevice
{
    private readonly List<Wav16PcmData?> _sounds = [];
    private int _loadedSoundCount;
    private readonly AudioVoicePool _voices;
    private float _masterVolume = 1.0f;

    /// <inheritdoc />
    public string Name => "Aibou.Audio.Null";

    /// <inheritdoc />
    public int ExecutionOrder => 80;

    /// <inheritdoc />
    public float MasterVolume
    {
        get => _masterVolume;
        set => _masterVolume = System.Math.Clamp(value, 0.0f, 4.0f);
    }

    /// <summary>
    /// Gets the maximum number of simultaneous voices supported by the fixed voice pool.
    /// </summary>
    public int MaxVoices => _voices.Capacity;

    /// <summary>
    /// Gets the number of sounds loaded into this device.
    /// </summary>
    public int LoadedSoundCount => _loadedSoundCount;

    /// <summary>
    /// Gets the number of currently active voices.
    /// </summary>
    public int ActiveVoiceCount => _voices.ActiveCount;

    /// <summary>
    /// Gets the cumulative number of voices evicted via the steal-oldest policy.
    /// </summary>
    public int StolenVoiceCount => _voices.StolenCount;

    /// <summary>
    /// Gets the most recently set 3D listener position.
    /// </summary>
    public Vector3 ListenerPosition { get; private set; }

    /// <summary>
    /// Gets the most recently set 3D listener orientation.
    /// </summary>
    public Quaternion ListenerRotation { get; private set; } = Quaternion.Identity;

    /// <summary>
    /// Initializes a new instance of the <see cref="NullAudioDevice"/> class.
    /// </summary>
    public NullAudioDevice(int maxVoices = 32)
    {
        _voices = new AudioVoicePool(maxVoices);
    }

    /// <inheritdoc />
    public void Initialize(IAibouServiceProvider services) { }

    /// <inheritdoc />
    public void Tick(FrameContext context) { }

    /// <inheritdoc />
    public void Shutdown()
    {
        _voices.ReleaseAll();
    }

    /// <inheritdoc />
    public SoundHandle LoadSound(ReadOnlySpan<byte> oggOpus)
    {
        return LoadPcmSound(OpusOggDecoder.Decode(oggOpus));
    }

    /// <inheritdoc />
    public SoundHandle LoadPcmSound(Wav16PcmData pcm)
    {
        ArgumentNullException.ThrowIfNull(pcm);
        _sounds.Add(pcm);
        _loadedSoundCount++;
        return new SoundHandle((uint)_sounds.Count);
    }

    /// <inheritdoc />
    public bool UnloadSound(SoundHandle sound)
    {
        if (!sound.IsValid || sound.Value > (uint)_sounds.Count ||
            _sounds[(int)sound.Value - 1] is null)
        {
            return false;
        }

        for (int i = 0; i < _voices.Capacity; i++)
        {
            if (_voices.TryGetSlotState(i, out SoundHandle activeSound, out _, out _) && activeSound == sound)
            {
                _voices.ReleaseSlot(i);
            }
        }

        _sounds[(int)sound.Value - 1] = null;
        _loadedSoundCount--;
        return true;
    }

    /// <inheritdoc />
    public VoiceHandle Play(SoundHandle sound, in AudioPlayParams parameters)
    {
        if (!sound.IsValid || sound.Value > (uint)_sounds.Count || _sounds[(int)sound.Value - 1] is null)
        {
            return VoiceHandle.Invalid;
        }

        return _voices.Acquire(sound, in parameters, out _, out _);
    }

    /// <inheritdoc />
    public void Stop(VoiceHandle voice)
    {
        _voices.Release(voice, out _);
    }

    /// <inheritdoc />
    public void SetVoicePosition(VoiceHandle voice, Vector3 position)
    {
        _voices.TrySetPosition(voice, position, out _);
    }

    /// <inheritdoc />
    public void SetListener(Vector3 position, Quaternion rotation)
    {
        Span<AudioListener> listeners = stackalloc AudioListener[1];
        listeners[0] = new AudioListener(position, rotation);
        SetListeners(listeners);
    }

    /// <inheritdoc />
    public void SetListeners(ReadOnlySpan<AudioListener> listeners)
    {
        _voices.SetListeners(listeners);
        AudioListener listener = listeners[0];
        ListenerPosition = listener.Position;
        ListenerRotation = AudioListenerSelector.NormalizeRotation(listener.Rotation);
    }

    /// <summary>
    /// Checks whether <paramref name="voice"/> is currently active in the voice pool.
    /// </summary>
    public bool IsVoiceActive(VoiceHandle voice) => _voices.TryGetSlot(voice, out _);

    /// <summary>
    /// Retrieves the current 3D position of an active voice.
    /// </summary>
    public bool TryGetVoicePosition(VoiceHandle voice, out Vector3 position) =>
        _voices.TryGetPosition(voice, out position);

    /// <inheritdoc />
    public void Dispose()
    {
        Shutdown();
        _sounds.Clear();
        _loadedSoundCount = 0;
    }
}
