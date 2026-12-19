using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Diagnostics.CodeAnalysis;
using Aibou.Audio.Mixing;
using Aibou.Core.Hosting;

namespace Aibou.Audio.Linux;

/// <summary>
/// Mixes decoded WAV voices with Aibou's software mixer and streams PCM16 output through SDL3's automatic Linux audio backend.
/// </summary>
public sealed unsafe class LinuxAudioDevice : IAudioDevice
{
    private const int OutputSampleRate = 48000;
    private const int OutputChannels = 2;
    private const int ChunkFrames = 2048;
    private readonly object _sync = new();
    private readonly AudioMixer _mixer;
    private readonly List<SoundData?> _sounds = [];
    private readonly float[] _mixBuffer = new float[ChunkFrames * OutputChannels];
    private readonly byte[] _pcmBuffer = new byte[ChunkFrames * OutputChannels * sizeof(short)];
    private Sdl3AudioNative? _sdl;
    private nint _audioStream;
    private GCHandle _selfHandle;
    private bool _initializedAudioSubsystem;
    private bool _initialized;
    private bool _shutdown;
    private bool _disposed;
    private float _masterVolume = 1.0f;

    /// <inheritdoc />
    public string Name => "Aibou.Audio.Linux.SDL3";

    /// <inheritdoc />
    public int ExecutionOrder => 80;

    /// <summary>Gets whether SDL3 opened an active playback stream.</summary>
    public bool HasAudioEndpoint { get; private set; }

    /// <summary>Gets the number of active mixer voices.</summary>
    public int ActiveVoiceCount
    {
        get
        {
            lock (_sync)
            {
                return _mixer.ActiveVoiceCount;
            }
        }
    }

    /// <inheritdoc />
    public float MasterVolume
    {
        get
        {
            lock (_sync)
            {
                return _masterVolume;
            }
        }
        set
        {
            lock (_sync)
            {
                _masterVolume = System.Math.Clamp(value, 0.0f, 4.0f);
                _mixer.MasterBus.Volume = _masterVolume;
            }
        }
    }

    /// <summary>Initializes an SDL3 audio stream and a fixed-capacity software mixer.</summary>
    public LinuxAudioDevice(int maxVoices = 32)
    {
        _mixer = new AudioMixer(maxVoices);
        _mixer.MasterBus.Volume = _masterVolume;
    }

    /// <inheritdoc />
    public void Initialize(IAibouServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        lock (_sync)
        {
            if (_initialized)
            {
                return;
            }
            _initialized = true;
            if (!OperatingSystem.IsLinux())
            {
                return;
            }

            _sdl = Sdl3AudioNative.TryLoad();
            if (_sdl is null || _sdl.InitSubSystem(Sdl3AudioNative.InitAudio) == 0)
            {
                ReleaseNativeState();
                return;
            }
            _initializedAudioSubsystem = true;
            var specification = new Sdl3AudioNative.AudioSpec
            {
                Format = Sdl3AudioNative.AudioS16LittleEndian,
                Channels = OutputChannels,
                Frequency = OutputSampleRate
            };
            _selfHandle = GCHandle.Alloc(this, GCHandleType.Normal);
            _audioStream = _sdl.OpenAudioDeviceStream(
                Sdl3AudioNative.DefaultPlaybackDevice,
                &specification,
                &AudioStreamCallback,
                GCHandle.ToIntPtr(_selfHandle));
            if (_audioStream == nint.Zero || _sdl.ResumeAudioStreamDevice(_audioStream) == 0)
            {
                if (_audioStream != nint.Zero)
                {
                    _sdl.DestroyAudioStream(_audioStream);
                    _audioStream = nint.Zero;
                }
                if (_selfHandle.IsAllocated)
                {
                    _selfHandle.Free();
                }
                ReleaseNativeState();
                return;
            }
            HasAudioEndpoint = true;
        }
    }

    /// <inheritdoc />
    public void Tick(FrameContext context) { }

    /// <inheritdoc />
    public SoundHandle LoadSound(ReadOnlySpan<byte> oggOpus)
    {
        return LoadPcmSound(OpusOggDecoder.Decode(oggOpus));
    }

    /// <inheritdoc />
    public SoundHandle LoadPcmSound(Wav16PcmData pcm)
    {
        ArgumentNullException.ThrowIfNull(pcm);
        var sound = new SoundData(pcm.ToInterleavedFloat32(), pcm.Channels, pcm.SampleRate);
        lock (_sync)
        {
            if (_disposed)
            {
                return SoundHandle.Invalid;
            }
            _sounds.Add(sound);
            return new SoundHandle((uint)_sounds.Count);
        }
    }

    /// <inheritdoc />
    public bool UnloadSound(SoundHandle sound)
    {
        lock (_sync)
        {
            if (!sound.IsValid || sound.Value > (uint)_sounds.Count ||
                _sounds[(int)sound.Value - 1] is not SoundData data)
            {
                return false;
            }

            _mixer.StopPcmBuffer(data.Samples);
            _sounds[(int)sound.Value - 1] = null;
            return true;
        }
    }

    /// <inheritdoc />
    public VoiceHandle Play(SoundHandle sound, in AudioPlayParams parameters)
    {
        lock (_sync)
        {
            if (_disposed || !sound.IsValid || sound.Value > (uint)_sounds.Count ||
                _sounds[(int)sound.Value - 1] is not SoundData data)
            {
                return VoiceHandle.Invalid;
            }
            var mixParameters = new AudioMixPlayParams(
                Bus: AudioBusId.Sfx,
                Volume: parameters.Volume,
                Pitch: parameters.Pitch,
                Loop: parameters.Loop,
                Spatial: parameters.Spatial,
                Position: parameters.Position,
                MinDistance: parameters.MinDistance,
                MaxDistance: parameters.MaxDistance);
            return _mixer.Play(data.Samples, data.Channels, data.SampleRate, in mixParameters);
        }
    }

    /// <inheritdoc />
    public void Stop(VoiceHandle voice)
    {
        lock (_sync)
        {
            _mixer.Stop(voice);
        }
    }

    /// <inheritdoc />
    public void SetVoicePosition(VoiceHandle voice, Vector3 position)
    {
        lock (_sync)
        {
            _mixer.SetVoicePosition(voice, position);
        }
    }

    /// <inheritdoc />
    public void SetListener(Vector3 position, Quaternion rotation)
    {
        lock (_sync)
        {
            _mixer.SetListener(position, rotation);
        }
    }

    /// <inheritdoc />
    public void SetListeners(ReadOnlySpan<AudioListener> listeners)
    {
        lock (_sync)
        {
            _mixer.SetListeners(listeners);
        }
    }

    /// <inheritdoc />
    public void Shutdown()
    {
        nint stream;
        lock (_sync)
        {
            if (_shutdown)
            {
                return;
            }
            _shutdown = true;
            HasAudioEndpoint = false;
            stream = _audioStream;
            _audioStream = nint.Zero;
        }

        if (_sdl is not null && stream != nint.Zero)
        {
            _sdl.PauseAudioStreamDevice(stream);
            _sdl.DestroyAudioStream(stream);
        }

        lock (_sync)
        {
            _mixer.StopAll();
            if (_selfHandle.IsAllocated)
            {
                _selfHandle.Free();
            }
            ReleaseNativeState();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
        }
        Shutdown();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Exceptions must not cross the SDL3 unmanaged callback boundary.")]
    private static void AudioStreamCallback(nint userdata, nint stream, int additionalAmount, int totalAmount)
    {
        LinuxAudioDevice? device = null;
        try
        {
            if (userdata == nint.Zero || stream == nint.Zero || additionalAmount <= 0)
            {
                return;
            }
            if (GCHandle.FromIntPtr(userdata).Target is LinuxAudioDevice callbackDevice)
            {
                device = callbackDevice;
                device.FillAudioStream(stream, additionalAmount);
            }
        }
        catch (Exception)
        {
            if (device is not null)
            {
                device.HasAudioEndpoint = false;
            }
        }
    }

    private void FillAudioStream(nint stream, int requestedBytes)
    {
        lock (_sync)
        {
            if (_shutdown || _sdl is null || _audioStream == nint.Zero)
            {
                return;
            }

            int remaining = requestedBytes;
            while (remaining > 0)
            {
                int frames = System.Math.Min(ChunkFrames, System.Math.Max(1, (remaining + 3) / 4));
                int sampleCount = frames * OutputChannels;
                int byteCount = frames * OutputChannels * sizeof(short);
                _mixer.MixFrame(_mixBuffer.AsSpan(0, sampleCount), OutputSampleRate);
                Span<byte> pcm = _pcmBuffer.AsSpan(0, byteCount);
                for (int i = 0; i < sampleCount; i++)
                {
                    float sample = System.Math.Clamp(_mixBuffer[i], -1.0f, 1.0f);
                    short converted = (short)System.Math.Round(sample * (sample < 0.0f ? 32768.0f : 32767.0f));
                    BinaryPrimitives.WriteInt16LittleEndian(pcm.Slice(i * sizeof(short), sizeof(short)), converted);
                }
                fixed (byte* pcmPointer = _pcmBuffer)
                {
                    if (_sdl.PutAudioStreamData(stream, pcmPointer, byteCount) == 0)
                    {
                        return;
                    }
                }
                remaining -= byteCount;
            }
        }
    }

    private void ReleaseNativeState()
    {
        if (_sdl is not null)
        {
            if (_initializedAudioSubsystem)
            {
                _sdl.QuitSubSystem(Sdl3AudioNative.InitAudio);
                _initializedAudioSubsystem = false;
            }
            _sdl.Dispose();
            _sdl = null;
        }
    }

    private readonly record struct SoundData(float[] Samples, int Channels, int SampleRate);
}
