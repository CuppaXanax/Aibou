using System.Numerics;
using System.Runtime.InteropServices;
using Aibou.Core.Hosting;

namespace Aibou.Audio.XAudio2;

/// <summary>
/// Implements <see cref="IAudioDevice"/> on Windows using XAudio2 2.9 through AOT-safe COM vtable function pointers.
/// Gracefully degrades to a silent no-op mode when no audio output endpoint is present.
/// </summary>
public sealed unsafe class XAudio2Device : IAudioDevice
{
    private readonly AudioVoicePool _voices;
    private readonly List<PinnedSound?> _sounds = [];
    private readonly NativeVoiceSlot[] _nativeVoices;
    private readonly List<XAudio2PcmStream> _pcmStreams = [];

    private nint _libraryHandle;
    private nint _xaudio2;
    private nint _masteringVoice;
    private uint _masteringChannels;
    private bool _comInitialized;
    private bool _initialized;
    private bool _disposed;

    private float _masterVolume = 1.0f;

    /// <inheritdoc />
    public string Name => "Aibou.Audio.XAudio2";

    /// <inheritdoc />
    public int ExecutionOrder => 80;

    /// <summary>
    /// Gets a value indicating whether an XAudio2 engine and mastering voice were successfully initialized on a live audio endpoint.
    /// </summary>
    public bool HasAudioEndpoint { get; private set; }

    /// <summary>
    /// Gets the number of currently active voices in the fixed voice pool.
    /// </summary>
    public int ActiveVoiceCount => _voices.ActiveCount;

    /// <inheritdoc />
    public float MasterVolume
    {
        get => _masterVolume;
        set
        {
            _masterVolume = System.Math.Clamp(value, 0.0f, 4.0f);
            if (HasAudioEndpoint && _masteringVoice != 0)
            {
                XAudio2Native.SetVoiceVolume(_masteringVoice, _masterVolume);
            }
        }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="XAudio2Device"/> class.
    /// </summary>
    public XAudio2Device(int maxVoices = 32)
    {
        _voices = new AudioVoicePool(maxVoices);
        _nativeVoices = new NativeVoiceSlot[maxVoices];
    }

    /// <inheritdoc />
    public void Initialize(IAibouServiceProvider services)
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;

        if (!OperatingSystem.IsWindows())
        {
            HasAudioEndpoint = false;
            return;
        }

        int comHr = XAudio2Native.CoInitializeEx(0, XAudio2Native.CoInitMultithreaded);
        _comInitialized = comHr is 0 or 1;
        if (comHr < 0 && comHr != XAudio2Native.RpcEChangedMode)
        {
            HasAudioEndpoint = false;
            return;
        }

        if (!XAudio2Native.TryCreateXAudio2(out _xaudio2, out _libraryHandle))
        {
            HasAudioEndpoint = false;
            return;
        }

        int masterHr = XAudio2Native.CreateMasteringVoice(_xaudio2, out _masteringVoice);
        if (masterHr < 0 || _masteringVoice == 0)
        {
            // Headless / CI machines without an audio endpoint fail mastering voice creation; degrade gracefully.
            ReleaseXAudio2Engine();
            HasAudioEndpoint = false;
            return;
        }

        XAudio2Native.GetVoiceDetails(_masteringVoice, out var masterDetails);
        _masteringChannels = masterDetails.InputChannels;
        XAudio2Native.SetVoiceVolume(_masteringVoice, _masterVolume);
        XAudio2Native.StartEngine(_xaudio2);
        HasAudioEndpoint = true;
    }

    /// <inheritdoc />
    public void Tick(FrameContext context)
    {
        if (!HasAudioEndpoint)
        {
            return;
        }

        for (int i = 0; i < _nativeVoices.Length; i++)
        {
            nint voicePtr = _nativeVoices[i].SourceVoice;
            if (voicePtr == 0)
            {
                continue;
            }

            if (!_voices.TryGetSlotState(i, out _, out var parameters, out _))
            {
                continue;
            }

            XAudio2Native.GetVoiceState(voicePtr, out var state);
            if (state.BuffersQueued == 0)
            {
                _voices.ReleaseSlot(i);
                continue;
            }

            if (parameters.Spatial)
            {
                _voices.TryGetListenerSpacePosition(i, out Vector3 listenerSpacePosition);
                float gain = ComputeSpatialGain(listenerSpacePosition, parameters.Volume, parameters.MinDistance, parameters.MaxDistance);
                XAudio2Native.SetVoiceVolume(voicePtr, gain);
                SetSpatialOutputMatrix(voicePtr, listenerSpacePosition, _nativeVoices[i].Channels);
            }
        }

        foreach (XAudio2PcmStream stream in _pcmStreams)
        {
            stream.RefreshQueued();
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
        GCHandle pin = GCHandle.Alloc(pcm.Pcm16Bytes, GCHandleType.Pinned);
        byte* ptr = (byte*)pin.AddrOfPinnedObject();
        _sounds.Add(new PinnedSound(pcm, pin, ptr));
        return new SoundHandle((uint)_sounds.Count);
    }

    /// <inheritdoc />
    public bool UnloadSound(SoundHandle sound)
    {
        if (!sound.IsValid || sound.Value > (uint)_sounds.Count ||
            _sounds[(int)sound.Value - 1] is not PinnedSound pinned)
        {
            return false;
        }

        for (int i = 0; i < _nativeVoices.Length; i++)
        {
            if (_voices.TryGetSlotState(i, out SoundHandle activeSound, out _, out _) && activeSound == sound)
            {
                if (_nativeVoices[i].SourceVoice != 0)
                {
                    XAudio2Native.StopSourceVoice(_nativeVoices[i].SourceVoice);
                    XAudio2Native.FlushSourceBuffers(_nativeVoices[i].SourceVoice);
                }

                _voices.ReleaseSlot(i);
            }
        }

        if (pinned.Pin.IsAllocated)
        {
            pinned.Pin.Free();
        }

        _sounds[(int)sound.Value - 1] = null;
        return true;
    }

    /// <inheritdoc />
    public VoiceHandle Play(SoundHandle sound, in AudioPlayParams parameters)
    {
        if (!sound.IsValid || sound.Value > (uint)_sounds.Count ||
            _sounds[(int)sound.Value - 1] is not PinnedSound pinned)
        {
            return VoiceHandle.Invalid;
        }

        VoiceHandle handle = _voices.Acquire(sound, in parameters, out int slotIndex, out _);
        if (!HasAudioEndpoint || _xaudio2 == 0)
        {
            return handle;
        }

        ref NativeVoiceSlot nativeSlot = ref _nativeVoices[slotIndex];

        if (nativeSlot.SourceVoice == 0 ||
            nativeSlot.SampleRate != pinned.Data.SampleRate ||
            nativeSlot.Channels != pinned.Data.Channels)
        {
            if (nativeSlot.SourceVoice != 0)
            {
                XAudio2Native.StopSourceVoice(nativeSlot.SourceVoice);
                XAudio2Native.DestroyVoice(nativeSlot.SourceVoice);
                nativeSlot.SourceVoice = 0;
            }

            var wfx = new XAudio2Native.WaveFormatEx
            {
                FormatTag = XAudio2Native.WaveFormatPcm,
                Channels = (ushort)pinned.Data.Channels,
                SamplesPerSec = (uint)pinned.Data.SampleRate,
                BitsPerSample = 16,
                BlockAlign = (ushort)(pinned.Data.Channels * 2),
                AvgBytesPerSec = (uint)(pinned.Data.SampleRate * pinned.Data.Channels * 2),
                ExtraSize = 0
            };

            if (XAudio2Native.CreateSourceVoice(_xaudio2, out nint createdVoice, in wfx) < 0 || createdVoice == 0)
            {
                return handle;
            }

            nativeSlot.SourceVoice = createdVoice;
            nativeSlot.SampleRate = pinned.Data.SampleRate;
            nativeSlot.Channels = pinned.Data.Channels;
        }
        else
        {
            XAudio2Native.StopSourceVoice(nativeSlot.SourceVoice);
            XAudio2Native.FlushSourceBuffers(nativeSlot.SourceVoice);
        }

        float gain = System.Math.Clamp(parameters.Volume, 0.0f, 4.0f);
        if (parameters.Spatial && _voices.TryGetListenerSpacePosition(slotIndex, out Vector3 listenerSpacePosition))
        {
            gain = ComputeSpatialGain(listenerSpacePosition, parameters.Volume, parameters.MinDistance, parameters.MaxDistance);
            SetSpatialOutputMatrix(nativeSlot.SourceVoice, listenerSpacePosition, nativeSlot.Channels);
        }

        float pitch = System.Math.Clamp(parameters.Pitch, 0.125f, 4.0f);
        XAudio2Native.SetVoiceVolume(nativeSlot.SourceVoice, gain);
        XAudio2Native.SetFrequencyRatio(nativeSlot.SourceVoice, pitch);

        if (!parameters.Spatial && _masteringChannels == 2 && (nativeSlot.Channels == 1 || nativeSlot.Channels == 2))
        {
            float pan = System.Math.Clamp(parameters.Pan, -1.0f, 1.0f);
            float left = System.Math.Min(1.0f, 1.0f - pan);
            float right = System.Math.Min(1.0f, 1.0f + pan);
            if (nativeSlot.Channels == 1)
            {
                float* matrix = stackalloc float[2] { left, right };
                XAudio2Native.SetOutputMatrix(nativeSlot.SourceVoice, _masteringVoice, 1, 2, matrix);
            }
            else
            {
                float* matrix = stackalloc float[4] { left, 0f, 0f, right };
                XAudio2Native.SetOutputMatrix(nativeSlot.SourceVoice, _masteringVoice, 2, 2, matrix);
            }
        }

        var buffer = new XAudio2Native.XAudio2Buffer
        {
            Flags = XAudio2Native.XAudio2EndOfStream,
            AudioBytes = (uint)pinned.Data.Pcm16Bytes.Length,
            AudioData = pinned.Pointer,
            LoopCount = parameters.Loop ? XAudio2Native.XAudio2LoopInfinite : 0u
        };

        if (XAudio2Native.SubmitSourceBuffer(nativeSlot.SourceVoice, in buffer) >= 0)
        {
            XAudio2Native.StartSourceVoice(nativeSlot.SourceVoice);
        }

        return handle;
    }

    /// <inheritdoc />
    public IPcmAudioStream CreatePcmStream(int sampleRate, int channels, int bufferSamples)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var stream = new XAudio2PcmStream(this, sampleRate, channels, bufferSamples);
        _pcmStreams.Add(stream);
        return stream;
    }

    /// <inheritdoc />
    public void Stop(VoiceHandle voice)
    {
        if (!_voices.Release(voice, out int slotIndex))
        {
            return;
        }

        if (HasAudioEndpoint && _nativeVoices[slotIndex].SourceVoice != 0)
        {
            XAudio2Native.StopSourceVoice(_nativeVoices[slotIndex].SourceVoice);
            XAudio2Native.FlushSourceBuffers(_nativeVoices[slotIndex].SourceVoice);
        }
    }

    /// <inheritdoc />
    public void SetVoicePosition(VoiceHandle voice, Vector3 position)
    {
        if (!_voices.TrySetPosition(voice, position, out int slotIndex))
        {
            return;
        }

        if (HasAudioEndpoint &&
            _nativeVoices[slotIndex].SourceVoice != 0 &&
            _voices.TryGetSlotState(slotIndex, out _, out var parameters, out _) &&
            parameters.Spatial &&
            _voices.TryGetListenerSpacePosition(slotIndex, out Vector3 listenerSpacePosition))
        {
            float gain = ComputeSpatialGain(listenerSpacePosition, parameters.Volume, parameters.MinDistance, parameters.MaxDistance);
            XAudio2Native.SetVoiceVolume(_nativeVoices[slotIndex].SourceVoice, gain);
            SetSpatialOutputMatrix(_nativeVoices[slotIndex].SourceVoice, listenerSpacePosition, _nativeVoices[slotIndex].Channels);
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
        if (!HasAudioEndpoint)
        {
            return;
        }

        for (int i = 0; i < _nativeVoices.Length; i++)
        {
            nint voicePtr = _nativeVoices[i].SourceVoice;
            if (voicePtr == 0 ||
                !_voices.TryGetSlotState(i, out _, out AudioPlayParams parameters, out _) ||
                !parameters.Spatial ||
                !_voices.TryGetListenerSpacePosition(i, out Vector3 listenerSpacePosition))
            {
                continue;
            }

            float gain = ComputeSpatialGain(listenerSpacePosition, parameters.Volume, parameters.MinDistance, parameters.MaxDistance);
            XAudio2Native.SetVoiceVolume(voicePtr, gain);
            SetSpatialOutputMatrix(voicePtr, listenerSpacePosition, _nativeVoices[i].Channels);
        }
    }

    /// <inheritdoc />
    public void Shutdown()
    {
        foreach (XAudio2PcmStream stream in _pcmStreams.ToArray())
        {
            stream.Dispose();
        }
        _pcmStreams.Clear();
        _voices.ReleaseAll();
        for (int i = 0; i < _nativeVoices.Length; i++)
        {
            if (_nativeVoices[i].SourceVoice != 0)
            {
                XAudio2Native.StopSourceVoice(_nativeVoices[i].SourceVoice);
                XAudio2Native.DestroyVoice(_nativeVoices[i].SourceVoice);
                _nativeVoices[i] = default;
            }
        }

        ReleaseXAudio2Engine();
        HasAudioEndpoint = false;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        Shutdown();

        for (int i = 0; i < _sounds.Count; i++)
        {
            if (_sounds[i] is PinnedSound sound && sound.Pin.IsAllocated)
            {
                sound.Pin.Free();
            }
        }
        _sounds.Clear();

        if (_comInitialized)
        {
            XAudio2Native.CoUninitialize();
            _comInitialized = false;
        }
    }

    private static float ComputeSpatialGain(Vector3 sourcePosition, float baseVolume, float minDistance, float maxDistance)
    {
        float dist = sourcePosition.Length();
        float minD = System.Math.Max(0.01f, minDistance);
        float maxD = System.Math.Max(minD + 0.01f, maxDistance);
        float atten = dist <= minD
            ? 1.0f
            : dist >= maxD
                ? 0.0f
                : 1.0f - ((dist - minD) / (maxD - minD));
        return System.Math.Clamp(baseVolume * atten, 0.0f, 4.0f);
    }

    private void SetSpatialOutputMatrix(nint sourceVoice, Vector3 listenerSpacePosition, int sourceChannels)
    {
        if (_masteringChannels != 2 || sourceChannels is not (1 or 2))
        {
            return;
        }

        float distanceSquared = listenerSpacePosition.LengthSquared();
        float pan = distanceSquared > 1e-8f
            ? System.Math.Clamp(listenerSpacePosition.X / MathF.Sqrt(distanceSquared), -1.0f, 1.0f)
            : 0.0f;
        float left = System.Math.Min(1.0f, 1.0f - pan);
        float right = System.Math.Min(1.0f, 1.0f + pan);
        if (sourceChannels == 1)
        {
            float* matrix = stackalloc float[2] { left, right };
            XAudio2Native.SetOutputMatrix(sourceVoice, _masteringVoice, 1, 2, matrix);
        }
        else
        {
            float* matrix = stackalloc float[4] { left, 0.0f, 0.0f, right };
            XAudio2Native.SetOutputMatrix(sourceVoice, _masteringVoice, 2, 2, matrix);
        }
    }

    private void ReleaseXAudio2Engine()
    {
        if (_masteringVoice != 0)
        {
            XAudio2Native.DestroyVoice(_masteringVoice);
            _masteringVoice = 0;
        }
        if (_xaudio2 != 0)
        {
            XAudio2Native.StopEngine(_xaudio2);
            XAudio2Native.Release(_xaudio2);
            _xaudio2 = 0;
        }

        if (_libraryHandle != 0)
        {
            NativeLibrary.Free(_libraryHandle);
            _libraryHandle = 0;
        }
    }

    private unsafe sealed class XAudio2PcmStream : IPcmAudioStream
    {
            private readonly XAudio2Device _device;
            private readonly Queue<PcmBuffer> _buffers = new();
            private readonly int _capacity;
            private nint _sourceVoice;
            private int _queuedSamples;
            private bool _disposed;
            private float _volume = 1f;

            public int SampleRate { get; }
            public int Channels { get; }
            public int QueuedSamples => _queuedSamples;
            public float Volume
            {
                get => _volume;
                set
                {
                    _volume = System.Math.Clamp(value, 0f, 4f);
                    if (_sourceVoice != 0)
                    {
                        XAudio2Native.SetVoiceVolume(_sourceVoice, _volume);
                    }
                }
            }

            public XAudio2PcmStream(XAudio2Device device, int sampleRate, int channels, int bufferSamples)
            {
                if (sampleRate <= 0 || channels is < 1 or > 8 || bufferSamples < channels)
                {
                    throw new ArgumentOutOfRangeException(nameof(bufferSamples));
                }

                _device = device;
                SampleRate = sampleRate;
                Channels = channels;
                _capacity = bufferSamples - bufferSamples % channels;
                if (device.HasAudioEndpoint && device._xaudio2 != 0)
                {
                    var format = new XAudio2Native.WaveFormatEx
                    {
                        FormatTag = XAudio2Native.WaveFormatPcm,
                        Channels = (ushort)channels,
                        SamplesPerSec = (uint)sampleRate,
                        BitsPerSample = 16,
                        BlockAlign = (ushort)(channels * sizeof(short)),
                        AvgBytesPerSec = (uint)(sampleRate * channels * sizeof(short))
                    };
                    if (XAudio2Native.CreateSourceVoice(device._xaudio2, out _sourceVoice, in format) < 0)
                    {
                        _sourceVoice = 0;
                    }
                }
            }

            public int SubmitSamples(ReadOnlySpan<float> interleaved)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                int count = GetAcceptedCount(interleaved.Length);
                if (count == 0)
                {
                    return 0;
                }

                int bytes = checked(count * sizeof(short));
                nint memory = Marshal.AllocHGlobal(bytes);
                try
                {
                    short* dst = (short*)memory;
                    for (int i = 0; i < count; i++)
                    {
                        float sample = float.IsFinite(interleaved[i]) ? Math.Clamp(interleaved[i], -1f, 1f) : 0f;
                        dst[i] = (short)(sample * short.MaxValue);
                    }
                    QueueBuffer(memory, bytes, count);
                    return count;
                }
                catch
                {
                    Marshal.FreeHGlobal(memory);
                    throw;
                }
            }

            public int SubmitSamples(ReadOnlySpan<short> interleaved)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                int count = GetAcceptedCount(interleaved.Length);
                if (count == 0)
                {
                    return 0;
                }

                int bytes = checked(count * sizeof(short));
                nint memory = Marshal.AllocHGlobal(bytes);
                try
                {
                    interleaved[..count].CopyTo(new Span<short>((void*)memory, count));
                    QueueBuffer(memory, bytes, count);
                    return count;
                }
                catch
                {
                    Marshal.FreeHGlobal(memory);
                    throw;
                }
            }

            private int GetAcceptedCount(int length)
            {
                int available = _capacity - _queuedSamples;
                return Math.Min(length - length % Channels, available - available % Channels);
            }

            private void QueueBuffer(nint memory, int bytes, int samples)
            {
                if (_sourceVoice != 0)
                {
                    var buffer = new XAudio2Native.XAudio2Buffer
                    {
                        AudioBytes = (uint)bytes,
                        AudioData = (byte*)memory
                    };
                    int hr = XAudio2Native.SubmitSourceBuffer(_sourceVoice, in buffer);
                    if (hr < 0)
                    {
                        throw new InvalidOperationException($"XAudio2 rejected streaming PCM buffer (HRESULT 0x{hr:X8}).");
                    }
                    XAudio2Native.StartSourceVoice(_sourceVoice);
                }

                _buffers.Enqueue(new PcmBuffer(memory, samples));
                _queuedSamples += samples;
            }

            public void RefreshQueued()
            {
                if (_disposed || _sourceVoice == 0)
                {
                    return;
                }

                XAudio2Native.GetVoiceState(_sourceVoice, out var state);
                while (_buffers.Count > state.BuffersQueued)
                {
                    PcmBuffer completed = _buffers.Dequeue();
                    Marshal.FreeHGlobal(completed.Memory);
                    _queuedSamples -= completed.Samples;
                }
            }

            public void Reset()
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_sourceVoice != 0)
                {
                    XAudio2Native.StopSourceVoice(_sourceVoice);
                    XAudio2Native.FlushSourceBuffers(_sourceVoice);
                }
                ReleaseBuffers();
            }

            private void ReleaseBuffers()
            {
                while (_buffers.TryDequeue(out PcmBuffer buffer))
                {
                    Marshal.FreeHGlobal(buffer.Memory);
                }
                _queuedSamples = 0;
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                if (_sourceVoice != 0)
                {
                    XAudio2Native.StopSourceVoice(_sourceVoice);
                    XAudio2Native.FlushSourceBuffers(_sourceVoice);
                    XAudio2Native.DestroyVoice(_sourceVoice);
                    _sourceVoice = 0;
                }
                ReleaseBuffers();
                _device._pcmStreams.Remove(this);
            }

            private readonly record struct PcmBuffer(nint Memory, int Samples);
    }

    private readonly struct PinnedSound(Wav16PcmData data, GCHandle pin, byte* pointer)
    {
        public readonly Wav16PcmData Data = data;
        public readonly GCHandle Pin = pin;
        public readonly byte* Pointer = pointer;
    }

    private struct NativeVoiceSlot
    {
        public nint SourceVoice;
        public int SampleRate;
        public int Channels;
    }
}
