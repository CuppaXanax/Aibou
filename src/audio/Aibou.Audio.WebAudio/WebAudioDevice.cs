using System.Numerics;
using Aibou.Core.Hosting;

namespace Aibou.Audio.WebAudio;

/// <summary>
/// Implements <see cref="IAudioDevice"/> for browser WebAssembly using WebAudio via <see cref="IWebAudioBridge"/>.
/// Parses 16-bit PCM WAV data in managed C# and uploads Float32 PCM buffers once at load time.
/// </summary>
public sealed class WebAudioDevice : IAudioDevice
{
    private readonly IWebAudioBridge _bridge;
    private readonly AudioVoicePool _voices;
    private readonly List<double?> _soundDurations = [];
    private readonly double[] _slotEndTimes;
    private readonly List<WebPcmStream> _pcmStreams = [];
    private double _elapsedSeconds;
    private int _soundCount;
    private float _masterVolume = 1.0f;

    /// <inheritdoc />
    public string Name => "Aibou.Audio.WebAudio";

    /// <inheritdoc />
    public int ExecutionOrder => 80;

    /// <inheritdoc />
    public float MasterVolume
    {
        get => _masterVolume;
        set
        {
            _masterVolume = System.Math.Clamp(value, 0.0f, 4.0f);
            _bridge.SetMasterVolume(_masterVolume);
        }
    }

    /// <summary>
    /// Gets the number of active voices tracked by the fixed voice pool.
    /// </summary>
    public int ActiveVoiceCount => _voices.ActiveCount;

    /// <summary>
    /// Initializes a new instance of the <see cref="WebAudioDevice"/> class.
    /// </summary>
    public WebAudioDevice(IWebAudioBridge? bridge = null, int maxVoices = 32)
    {
        _bridge = bridge ?? new NullWebAudioBridge();
        _voices = new AudioVoicePool(maxVoices);
        _slotEndTimes = new double[_voices.Capacity];
    }

    /// <summary>
    /// Returns <c>true</c> if <paramref name="voice"/> currently occupies an active voice slot.
    /// </summary>
    public bool IsVoiceActive(VoiceHandle voice) => _voices.TryGetSlot(voice, out _);

    /// <inheritdoc />
    public void Initialize(IAibouServiceProvider services)
    {
        _bridge.InitAudio();
        _bridge.SetMasterVolume(_masterVolume);
        _bridge.SetListener(0.0f, 0.0f, 0.0f, 0.0f, 0.0f, -1.0f, 0.0f, 1.0f, 0.0f);
    }

    /// <inheritdoc />
    public void Tick(FrameContext context)
    {
        _elapsedSeconds += context.DeltaTimeSeconds > 0.0 ? context.DeltaTimeSeconds : 0.0;
        for (int i = 0; i < _slotEndTimes.Length; i++)
        {
            if (_slotEndTimes[i] > 0.0 && _elapsedSeconds >= _slotEndTimes[i])
            {
                _slotEndTimes[i] = 0.0;
                _voices.ReleaseSlot(i);
            }
        }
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
        float[] floatPcm = pcm.ToInterleavedFloat32();
        int soundId = ++_soundCount;
        _soundDurations.Add(pcm.DurationSeconds);
        _bridge.LoadSound(soundId, pcm.SampleRate, pcm.Channels, floatPcm);
        return new SoundHandle((uint)soundId);
    }

    /// <inheritdoc />
    public bool UnloadSound(SoundHandle sound)
    {
        if (!sound.IsValid || sound.Value > (uint)_soundCount ||
            _soundDurations[(int)sound.Value - 1] is null)
        {
            return false;
        }

        for (int i = 0; i < _voices.Capacity; i++)
        {
            if (_voices.TryGetSlotState(i, out SoundHandle activeSound, out _, out _) && activeSound == sound)
            {
                _bridge.StopVoice(i);
                _voices.ReleaseSlot(i);
                _slotEndTimes[i] = 0.0;
            }
        }

        _bridge.UnloadSound((int)sound.Value);
        _soundDurations[(int)sound.Value - 1] = null;
        return true;
    }

    /// <inheritdoc />
    public VoiceHandle Play(SoundHandle sound, in AudioPlayParams parameters)
    {
        if (!sound.IsValid || sound.Value > (uint)_soundCount ||
            _soundDurations[(int)sound.Value - 1] is not double duration)
        {
            return VoiceHandle.Invalid;
        }

        VoiceHandle handle = _voices.Acquire(sound, in parameters, out int slotIndex, out _);
        if (parameters.Loop)
        {
            _slotEndTimes[slotIndex] = double.PositiveInfinity;
        }
        else
        {
            float pitch = System.Math.Clamp(parameters.Pitch, 0.05f, 16.0f);
            _slotEndTimes[slotIndex] = _elapsedSeconds + (duration / pitch);
        }

        Vector3 position = parameters.Position;
        if (parameters.Spatial && _voices.TryGetListenerSpacePosition(slotIndex, out Vector3 listenerSpacePosition))
        {
            position = listenerSpacePosition;
        }

        _bridge.PlayVoice(
            slotIndex,
            (int)sound.Value,
            parameters.Volume,
            parameters.Pitch,
            parameters.Loop,
            parameters.Spatial,
            position.X,
            position.Y,
            position.Z,
            parameters.MinDistance,
            parameters.MaxDistance,
            parameters.Pan);
        return handle;
    }

    /// <inheritdoc />
    public IPcmAudioStream CreatePcmStream(int sampleRate, int channels, int bufferSamples)
    {
        if (sampleRate <= 0 || channels is < 1 or > 8 || bufferSamples < channels)
        {
            throw new ArgumentOutOfRangeException(nameof(bufferSamples));
        }

        int streamId = _bridge.CreatePcmStream(sampleRate, channels, bufferSamples);
        var stream = new WebPcmStream(this, _bridge, streamId, sampleRate, channels, bufferSamples);
        _pcmStreams.Add(stream);
        return stream;
    }

    /// <inheritdoc />
    public void Stop(VoiceHandle voice)
    {
        if (_voices.Release(voice, out int slotIndex))
        {
            _slotEndTimes[slotIndex] = 0.0;
            _bridge.StopVoice(slotIndex);
        }
    }

    /// <inheritdoc />
    public void SetVoicePosition(VoiceHandle voice, Vector3 position)
    {
        if (_voices.TrySetPosition(voice, position, out int slotIndex))
        {
            if (_voices.TryGetListenerSpacePosition(slotIndex, out Vector3 listenerSpacePosition))
            {
                position = listenerSpacePosition;
            }

            _bridge.SetVoicePosition(slotIndex, position.X, position.Y, position.Z);
        }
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
        for (int i = 0; i < _voices.Capacity; i++)
        {
            if (_voices.TryGetSlotState(i, out _, out AudioPlayParams parameters, out _) &&
                parameters.Spatial &&
                _voices.TryGetListenerSpacePosition(i, out Vector3 listenerSpacePosition))
            {
                _bridge.SetVoicePosition(i, listenerSpacePosition.X, listenerSpacePosition.Y, listenerSpacePosition.Z);
            }
        }
    }

    /// <inheritdoc />
    public void Shutdown()
    {
        Array.Clear(_slotEndTimes);
        _voices.ReleaseAll();
        foreach (WebPcmStream stream in _pcmStreams.ToArray())
        {
            stream.Reset();
        }
        _bridge.ShutdownAudio();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (WebPcmStream stream in _pcmStreams.ToArray())
        {
            stream.Dispose();
        }
        Shutdown();
    }

    private sealed class WebPcmStream : IPcmAudioStream
    {
        private readonly WebAudioDevice _device;
        private readonly IWebAudioBridge _bridge;
        private readonly int _streamId;
        private readonly int _capacity;
        private bool _disposed;
        private float _volume = 1f;

        public int SampleRate { get; }
        public int Channels { get; }
        public int QueuedSamples => _disposed ? 0 : _bridge.GetPcmStreamQueuedSamples(_streamId);
        public float Volume
        {
            get => _volume;
            set
            {
                _volume = Math.Clamp(value, 0f, 4f);
                if (!_disposed)
                {
                    _bridge.SetPcmStreamVolume(_streamId, _volume);
                }
            }
        }

        public WebPcmStream(WebAudioDevice device, IWebAudioBridge bridge, int streamId, int sampleRate, int channels, int bufferSamples)
        {
            _device = device;
            _bridge = bridge;
            _streamId = streamId;
            SampleRate = sampleRate;
            Channels = channels;
            _capacity = bufferSamples - bufferSamples % channels;
        }

        public int SubmitSamples(ReadOnlySpan<float> interleaved)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            int count = GetAcceptedCount(interleaved.Length);
            return count == 0 ? 0 : _bridge.SubmitPcmStream(_streamId, interleaved[..count].ToArray());
        }

        public int SubmitSamples(ReadOnlySpan<short> interleaved)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            int count = GetAcceptedCount(interleaved.Length);
            if (count == 0)
            {
                return 0;
            }

            float[] samples = new float[count];
            for (int i = 0; i < count; i++)
            {
                samples[i] = interleaved[i] / 32768f;
            }
            return _bridge.SubmitPcmStream(_streamId, samples);
        }

        private int GetAcceptedCount(int sampleCount)
        {
            int available = Math.Max(0, _capacity - QueuedSamples);
            available -= available % Channels;
            return Math.Min(sampleCount - sampleCount % Channels, available);
        }

        public void Reset()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _bridge.ResetPcmStream(_streamId);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _bridge.DestroyPcmStream(_streamId);
            _device._pcmStreams.Remove(this);
        }
    }
}
