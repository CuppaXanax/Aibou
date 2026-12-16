using System.Numerics;
using Aibou.Core.Hosting;

namespace Aibou.Audio.Web;

/// <summary>
/// Implements <see cref="IAudioDevice"/> for browser WebAssembly using WebAudio via <see cref="IWebAudioBridge"/>.
/// Parses 16-bit PCM WAV data in managed C# and uploads Float32 PCM buffers once at load time.
/// </summary>
public sealed class WebAudioDevice : IAudioDevice
{
    private readonly IWebAudioBridge _bridge;
    private readonly AudioVoicePool _voices;
    private readonly List<double> _soundDurations = [];
    private readonly double[] _slotEndTimes;
    private double _elapsedSeconds;
    private int _soundCount;
    private float _masterVolume = 1.0f;

    /// <inheritdoc />
    public string Name => "Aibou.Audio.Web";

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
    public SoundHandle LoadSound(ReadOnlySpan<byte> wav16Pcm)
    {
        Wav16PcmData decoded = Wav16PcmDecoder.Decode(wav16Pcm);
        float[] floatPcm = decoded.ToInterleavedFloat32();
        int soundId = ++_soundCount;
        _soundDurations.Add(decoded.DurationSeconds);
        _bridge.LoadSound(soundId, decoded.SampleRate, decoded.Channels, floatPcm);
        return new SoundHandle((uint)soundId);
    }

    /// <inheritdoc />
    public VoiceHandle Play(SoundHandle sound, in AudioPlayParams parameters)
    {
        if (!sound.IsValid || sound.Value > (uint)_soundCount)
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
            double duration = _soundDurations[(int)(sound.Value - 1)];
            _slotEndTimes[slotIndex] = _elapsedSeconds + (duration / pitch);
        }

        _bridge.PlayVoice(
            slotIndex,
            (int)sound.Value,
            parameters.Volume,
            parameters.Pitch,
            parameters.Loop,
            parameters.Spatial,
            parameters.Position.X,
            parameters.Position.Y,
            parameters.Position.Z,
            parameters.MinDistance,
            parameters.MaxDistance,
            parameters.Pan);
        return handle;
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
            _bridge.SetVoicePosition(slotIndex, position.X, position.Y, position.Z);
        }
    }

    /// <inheritdoc />
    public void SetListener(Vector3 position, Quaternion rotation)
    {
        Quaternion q = rotation.LengthSquared() > 1e-8f ? Quaternion.Normalize(rotation) : Quaternion.Identity;
        Vector3 forward = Vector3.Transform(-Vector3.UnitZ, q);
        Vector3 up = Vector3.Transform(Vector3.UnitY, q);
        _bridge.SetListener(position.X, position.Y, position.Z, forward.X, forward.Y, forward.Z, up.X, up.Y, up.Z);
    }

    /// <inheritdoc />
    public void Shutdown()
    {
        Array.Clear(_slotEndTimes);
        _voices.ReleaseAll();
        _bridge.ShutdownAudio();
    }

    /// <inheritdoc />
    public void Dispose() => Shutdown();
}
