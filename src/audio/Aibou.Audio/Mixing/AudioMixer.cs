using System.Numerics;
using Aibou.Audio.Spatial;

namespace Aibou.Audio.Mixing;

/// <summary>
/// Implements a fixed-capacity, zero-steady-state-allocation float32 stereo audio mixer featuring
/// hierarchical mixing buses, sidechain ducking, priority-aware voice stealing, per-voice resampling,
/// 3D spatialization with Doppler shift and occlusion filtering, bus DSP chains, and a soft-clipping master limiter.
/// </summary>
public sealed class AudioMixer
{
    private const int DefaultInitialScratchFrames = 2048;
    private const float LimiterKnee = 0.8f;
    private const float LimiterHeadroom = 0.2f;

    private struct VoiceState
    {
        public bool Active;
        public ushort Generation;
        public ulong Sequence;
        public AudioBusId Bus;
        public int BusSlotIndex;
        public AudioVoicePriority Priority;
        public float Volume;
        public float Pitch;
        public bool Loop;
        public bool Spatial;
        public Vector3 Position;
        public Vector3 Velocity;
        public int ListenerIndex;
        public float MinDistance;
        public float MaxDistance;
        public float Occlusion;
        public AudioAttenuationModel Attenuation;
        public float[]? PcmBuffer;
        public int PcmFrameCount;
        public int SourceChannels;
        public int SourceSampleRate;
        public double FramePosition;
        public float FilterStateL;
        public float FilterStateR;
    }

    private struct BusEntry
    {
        public AudioBus Bus;
        public int ParentSlotIndex;
        public int Depth;
        public float[] ScratchBuffer;
        public float DuckGain;
    }

    private struct DuckingState
    {
        public AudioDuckingRule Rule;
        public int SourceBusSlot;
        public int TargetBusSlot;
        public float CurrentGain;
    }

    private readonly VoiceState[] _voices;
    private readonly Dictionary<int, int> _busSlotById = [];
    private BusEntry[] _buses = new BusEntry[8];
    private int _busCount;
    private int _maxBusDepth;
    private DuckingState[] _duckingRules = [];
    private int _duckingCount;

    private ulong _sequence;
    private int _activeVoiceCount;
    private int _stolenVoiceCount;

    private Vector3 _listenerPosition;
    private Quaternion _listenerRotation = Quaternion.Identity;
    private Vector3 _listenerVelocity;
    private readonly AudioListener[] _listeners = new AudioListener[AudioListenerSelector.MaxListeners];
    private int _listenerCount = 1;

    /// <summary>
    /// Gets the maximum number of simultaneous voices supported by this mixer.
    /// </summary>
    public int MaxVoices => _voices.Length;

    /// <summary>
    /// Gets the number of currently active voices.
    /// </summary>
    public int ActiveVoiceCount => _activeVoiceCount;

    /// <summary>
    /// Gets the cumulative count of voices evicted via priority-aware voice stealing.
    /// </summary>
    public int StolenVoiceCount => _stolenVoiceCount;

    /// <summary>
    /// Gets the number of registered mixing buses (including built-in buses).
    /// </summary>
    public int BusCount => _busCount;

    /// <summary>
    /// Gets the root master output bus.
    /// </summary>
    public AudioBus MasterBus => _buses[0].Bus;

    /// <summary>
    /// Initializes a new instance of the <see cref="AudioMixer"/> class with built-in mixing buses
    /// (<see cref="AudioBusId.Master"/>, <see cref="AudioBusId.Music"/>, <see cref="AudioBusId.Sfx"/>,
    /// <see cref="AudioBusId.Voice"/>, <see cref="AudioBusId.Ambience"/>, and <see cref="AudioBusId.Ui"/>).
    /// </summary>
    /// <param name="maxVoices">Maximum simultaneous voice capacity (default <c>64</c>).</param>
    public AudioMixer(int maxVoices = 64)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxVoices, 0);
        if (maxVoices > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(maxVoices), maxVoices, "Voice pool capacity cannot exceed 65535.");
        }

        _voices = new VoiceState[maxVoices];
        for (int i = 0; i < maxVoices; i++)
        {
            _voices[i].Generation = 1;
        }

        _listeners[0] = new AudioListener(Vector3.Zero, Quaternion.Identity);
        RegisterBuiltInBus(AudioBusId.Master, "Master", AudioBusId.Master, parentSlot: -1, depth: 0);
        RegisterBus(AudioBusId.Music, "Music", AudioBusId.Master);
        RegisterBus(AudioBusId.Sfx, "Sfx", AudioBusId.Master);
        RegisterBus(AudioBusId.Voice, "Voice", AudioBusId.Master);
        RegisterBus(AudioBusId.Ambience, "Ambience", AudioBusId.Master);
        RegisterBus(AudioBusId.Ui, "Ui", AudioBusId.Master);
    }

    /// <summary>
    /// Registers a custom child mixing bus routed into <paramref name="parentId"/>.
    /// </summary>
    /// <param name="id">Unique bus identifier.</param>
    /// <param name="name">Display name for the bus.</param>
    /// <param name="parentId">Parent bus identifier (must already be registered).</param>
    /// <returns>The newly registered <see cref="AudioBus"/> instance.</returns>
    public AudioBus RegisterBus(AudioBusId id, string name, AudioBusId parentId)
    {
        if (_busSlotById.ContainsKey(id.Value))
        {
            throw new ArgumentException($"Audio bus {id.Value} is already registered.", nameof(id));
        }

        if (!_busSlotById.TryGetValue(parentId.Value, out int parentSlot))
        {
            throw new ArgumentException($"Parent audio bus {parentId.Value} is not registered.", nameof(parentId));
        }

        int depth = _buses[parentSlot].Depth + 1;
        return RegisterBuiltInBus(id, name, parentId, parentSlot, depth);
    }

    /// <summary>
    /// Retrieves a registered mixing bus by its identifier.
    /// </summary>
    /// <param name="id">Bus identifier.</param>
    /// <returns>The matching <see cref="AudioBus"/>.</returns>
    public AudioBus GetBus(AudioBusId id)
    {
        if (!_busSlotById.TryGetValue(id.Value, out int slot))
        {
            throw new KeyNotFoundException($"Audio bus {id.Value} is not registered.");
        }

        return _buses[slot].Bus;
    }

    /// <summary>
    /// Attempts to retrieve a registered mixing bus by its identifier.
    /// </summary>
    public bool TryGetBus(AudioBusId id, out AudioBus? bus)
    {
        if (_busSlotById.TryGetValue(id.Value, out int slot))
        {
            bus = _buses[slot].Bus;
            return true;
        }

        bus = null;
        return false;
    }

    /// <summary>
    /// Registers a sidechain ducking rule between two registered mixing buses.
    /// </summary>
    /// <param name="rule">Ducking configuration rule.</param>
    public void AddDuckingRule(AudioDuckingRule rule)
    {
        if (!_busSlotById.TryGetValue(rule.SourceBus.Value, out int sourceSlot))
        {
            throw new ArgumentException($"Source bus {rule.SourceBus.Value} is not registered.", nameof(rule));
        }

        if (!_busSlotById.TryGetValue(rule.TargetBus.Value, out int targetSlot))
        {
            throw new ArgumentException($"Target bus {rule.TargetBus.Value} is not registered.", nameof(rule));
        }

        if (sourceSlot == targetSlot)
        {
            throw new ArgumentException("Source and target buses of a ducking rule must be distinct.", nameof(rule));
        }

        AudioDuckingRule clampedRule = rule with
        {
            DuckGain = Math.Clamp(rule.DuckGain, 0.0f, 1.0f),
            ThresholdLinear = MathF.Max(0.0f, rule.ThresholdLinear),
            AttackSeconds = MathF.Max(0.001f, rule.AttackSeconds),
            ReleaseSeconds = MathF.Max(0.001f, rule.ReleaseSeconds),
        };

        if (_duckingCount == _duckingRules.Length)
        {
            int newSize = _duckingRules.Length == 0 ? 4 : _duckingRules.Length * 2;
            Array.Resize(ref _duckingRules, newSize);
        }

        _duckingRules[_duckingCount++] = new DuckingState
        {
            Rule = clampedRule,
            SourceBusSlot = sourceSlot,
            TargetBusSlot = targetSlot,
            CurrentGain = 1.0f,
        };
    }

    /// <summary>
    /// Updates the 3D audio listener transform and velocity used for spatial panning and Doppler calculation.
    /// </summary>
    public void SetListener(Vector3 position, Quaternion rotation, Vector3 velocity = default)
    {
        Span<AudioListener> listeners = stackalloc AudioListener[1];
        listeners[0] = new AudioListener(position, rotation);
        SetListeners(listeners);
        _listenerVelocity = velocity;
    }

    /// <summary>
    /// Sets one to four listeners and re-evaluates active spatial voices without allocating.
    /// A voice retains its current listener until another is closer by more than
    /// <see cref="AudioListenerSelector.ListenerSwitchHysteresisMeters"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The span does not contain between one and four listeners.</exception>
    public void SetListeners(ReadOnlySpan<AudioListener> listeners)
    {
        AudioListenerSelector.ValidateListenerCount(listeners);
        _listenerCount = listeners.Length;
        for (int i = 0; i < listeners.Length; i++)
        {
            AudioListener listener = listeners[i];
            _listeners[i] = listener with { Rotation = AudioListenerSelector.NormalizeRotation(listener.Rotation) };
        }

        _listenerPosition = _listeners[0].Position;
        _listenerRotation = _listeners[0].Rotation;
        _listenerVelocity = Vector3.Zero;

        for (int i = 0; i < _voices.Length; i++)
        {
            ref VoiceState voice = ref _voices[i];
            if (voice.Active && voice.Spatial)
            {
                voice.ListenerIndex = AudioListenerSelector.SelectWithHysteresis(
                    _listeners.AsSpan(0, _listenerCount),
                    voice.Position,
                    voice.ListenerIndex);
            }
        }
    }

    /// <summary>
    /// Allocates a voice using priority-aware stealing and begins playback of mono or interleaved stereo float32 PCM audio.
    /// Steady-state calls reuse preallocated per-voice PCM storage and allocate zero managed bytes.
    /// </summary>
    /// <param name="stereoOrMonoPcm">Mono or interleaved stereo float32 PCM samples.</param>
    /// <param name="channels">Channel count (<c>1</c> for mono, <c>2</c> for stereo).</param>
    /// <param name="sampleRate">Source PCM sample rate in Hertz.</param>
    /// <param name="parameters">Playback, routing, priority, spatial, and occlusion parameters.</param>
    /// <returns>A generation-tagged <see cref="VoiceHandle"/>, or <see cref="VoiceHandle.Invalid"/> if playback could not start.</returns>
    public VoiceHandle Play(
        ReadOnlySpan<float> stereoOrMonoPcm,
        int channels,
        int sampleRate,
        in AudioMixPlayParams parameters)
    {
        if (stereoOrMonoPcm.IsEmpty || (channels != 1 && channels != 2) || sampleRate <= 0)
        {
            return VoiceHandle.Invalid;
        }

        int frameCount = stereoOrMonoPcm.Length / channels;
        if (frameCount <= 0)
        {
            return VoiceHandle.Invalid;
        }

        if (!_busSlotById.TryGetValue(parameters.Bus.Value, out int busSlot))
        {
            busSlot = 0; // Fallback to Master
        }

        int slotIndex = AcquireVoiceSlot(parameters.Priority, out bool stolen);
        if (slotIndex < 0)
        {
            return VoiceHandle.Invalid;
        }

        ref VoiceState slot = ref _voices[slotIndex];
        int sampleLength = frameCount * channels;
        if (slot.PcmBuffer is null || slot.PcmBuffer.Length < sampleLength)
        {
            slot.PcmBuffer = new float[sampleLength];
        }

        stereoOrMonoPcm.Slice(0, sampleLength).CopyTo(slot.PcmBuffer);

        if (stolen)
        {
            slot.Generation = NextGeneration(slot.Generation);
            _stolenVoiceCount++;
        }
        else
        {
            _activeVoiceCount++;
        }

        slot.Active = true;
        slot.Sequence = ++_sequence;
        slot.Bus = _buses[busSlot].Bus.Id;
        slot.BusSlotIndex = busSlot;
        slot.Priority = parameters.Priority;
        slot.Volume = Math.Clamp(parameters.Volume, 0.0f, 4.0f);
        slot.Pitch = Math.Clamp(parameters.Pitch, 0.1f, 8.0f);
        slot.Loop = parameters.Loop;
        slot.Spatial = parameters.Spatial;
        slot.Position = parameters.Position;
        slot.Velocity = parameters.Velocity;
        slot.ListenerIndex = parameters.Spatial
            ? AudioListenerSelector.SelectNearest(_listeners.AsSpan(0, _listenerCount), slot.Position)
            : 0;
        slot.MinDistance = MathF.Max(0.001f, parameters.MinDistance);
        slot.MaxDistance = MathF.Max(slot.MinDistance + 0.001f, parameters.MaxDistance);
        slot.Occlusion = Math.Clamp(parameters.Occlusion, 0.0f, 1.0f);
        slot.Attenuation = parameters.Attenuation;
        slot.PcmFrameCount = frameCount;
        slot.SourceChannels = channels;
        slot.SourceSampleRate = sampleRate;
        slot.FramePosition = 0.0;
        slot.FilterStateL = 0.0f;
        slot.FilterStateR = 0.0f;

        return VoiceHandle.Create(slotIndex, slot.Generation);
    }

    /// <summary>
    /// Immediately stops an active voice if the handle is still valid.
    /// </summary>
    public void Stop(VoiceHandle voice)
    {
        if (!TryResolveVoiceSlot(voice, out int slotIndex))
        {
            return;
        }

        ref VoiceState slot = ref _voices[slotIndex];
        slot.Active = false;
        slot.Generation = NextGeneration(slot.Generation);
        _activeVoiceCount--;
    }

    /// <summary>Stops all voices that reference the specified decoded PCM sample buffer.</summary>
    internal int StopPcmBuffer(float[] samples)
    {
        int stopped = 0;
        for (int i = 0; i < _voices.Length; i++)
        {
            ref VoiceState voice = ref _voices[i];
            if (voice.Active && ReferenceEquals(voice.PcmBuffer, samples))
            {
                voice.Active = false;
                voice.PcmBuffer = null;
                voice.Generation = NextGeneration(voice.Generation);
                _activeVoiceCount--;
                stopped++;
            }
        }

        return stopped;
    }

    /// <summary>
    /// Stops all active voices and resets all bus DSP effect chains.
    /// </summary>
    public void StopAll()
    {
        for (int i = 0; i < _voices.Length; i++)
        {
            if (_voices[i].Active)
            {
                _voices[i].Active = false;
                _voices[i].Generation = NextGeneration(_voices[i].Generation);
            }
        }

        _activeVoiceCount = 0;
        for (int i = 0; i < _busCount; i++)
        {
            _buses[i].Bus.ResetEffects();
            _buses[i].Bus.CurrentRmsLevel = 0.0f;
            _buses[i].Bus.CurrentDuckGain = 1.0f;
        }

        for (int i = 0; i < _duckingCount; i++)
        {
            _duckingRules[i].CurrentGain = 1.0f;
        }
    }

    /// <summary>
    /// Checks whether <paramref name="voice"/> refers to a currently active voice.
    /// </summary>
    public bool IsVoiceActive(VoiceHandle voice) => TryResolveVoiceSlot(voice, out _);

    /// <summary>
    /// Updates the world-space 3D position and optional velocity of an active voice.
    /// </summary>
    public bool SetVoicePosition(VoiceHandle voice, Vector3 position, Vector3 velocity = default)
    {
        if (!TryResolveVoiceSlot(voice, out int slotIndex))
        {
            return false;
        }

        _voices[slotIndex].Position = position;
        _voices[slotIndex].Velocity = velocity;
        if (_voices[slotIndex].Spatial)
        {
            _voices[slotIndex].ListenerIndex = AudioListenerSelector.SelectWithHysteresis(
                _listeners.AsSpan(0, _listenerCount),
                position,
                _voices[slotIndex].ListenerIndex);
        }
        return true;
    }

    /// <summary>
    /// Updates the normalized acoustic occlusion factor (<c>[0, 1]</c>) of an active voice.
    /// </summary>
    public bool SetVoiceOcclusion(VoiceHandle voice, float occlusion)
    {
        if (!TryResolveVoiceSlot(voice, out int slotIndex))
        {
            return false;
        }

        _voices[slotIndex].Occlusion = Math.Clamp(occlusion, 0.0f, 1.0f);
        return true;
    }

    /// <summary>
    /// Renders one audio frame into <paramref name="interleavedStereo"/>, running per-voice resampling,
    /// 3D spatialization, occlusion filtering, bus DSP chains, sidechain ducking, and the master soft-clipping limiter
    /// with zero steady-state managed allocations.
    /// </summary>
    /// <param name="interleavedStereo">Destination interleaved stereo float32 buffer.</param>
    /// <param name="sampleRate">Output audio sample rate in Hertz.</param>
    public void MixFrame(Span<float> interleavedStereo, int sampleRate)
    {
        interleavedStereo.Clear();
        if (sampleRate <= 0 || interleavedStereo.Length < 2)
        {
            return;
        }

        int sampleCount = interleavedStereo.Length & ~1;
        int frameCount = sampleCount >> 1;

        for (int b = 0; b < _busCount; b++)
        {
            ref BusEntry entry = ref _buses[b];
            if (entry.ScratchBuffer.Length < sampleCount)
            {
                entry.ScratchBuffer = new float[sampleCount];
            }

            entry.ScratchBuffer.AsSpan(0, sampleCount).Clear();
            entry.DuckGain = 1.0f;
        }

        RenderActiveVoices(frameCount, sampleRate);

        bool anySolo = false;
        for (int b = 1; b < _busCount; b++)
        {
            if (_buses[b].Bus.Solo)
            {
                anySolo = true;
                break;
            }
        }

        float blockDeltaSeconds = frameCount / (float)sampleRate;

        // Process non-master buses from deepest leaves up to depth 1.
        for (int depth = _maxBusDepth; depth >= 1; depth--)
        {
            for (int b = 1; b < _busCount; b++)
            {
                ref BusEntry entry = ref _buses[b];
                if (entry.Depth != depth)
                {
                    continue;
                }

                Span<float> busSpan = entry.ScratchBuffer.AsSpan(0, sampleCount);
                entry.Bus.ProcessEffects(busSpan, sampleRate);
                entry.Bus.CurrentRmsLevel = ComputeRms(busSpan);
            }

            for (int r = 0; r < _duckingCount; r++)
            {
                ref DuckingState state = ref _duckingRules[r];
                int sourceSlot = state.SourceBusSlot;
                if (_buses[sourceSlot].Depth != depth)
                {
                    continue;
                }

                float sourceRms = _buses[sourceSlot].Bus.CurrentRmsLevel;
                bool triggered = sourceRms >= state.Rule.ThresholdLinear;
                float targetGain = triggered ? state.Rule.DuckGain : 1.0f;
                float timeConstant = triggered ? state.Rule.AttackSeconds : state.Rule.ReleaseSeconds;
                float coeff = 1.0f - MathF.Exp(-blockDeltaSeconds / timeConstant);
                state.CurrentGain += (targetGain - state.CurrentGain) * coeff;

                int targetSlot = state.TargetBusSlot;
                if (state.CurrentGain < _buses[targetSlot].DuckGain)
                {
                    _buses[targetSlot].DuckGain = state.CurrentGain;
                }
            }

            for (int b = 1; b < _busCount; b++)
            {
                ref BusEntry entry = ref _buses[b];
                if (entry.Depth != depth)
                {
                    continue;
                }

                entry.Bus.CurrentDuckGain = entry.DuckGain;
                bool audible = !entry.Bus.Muted && (!anySolo || entry.Bus.Solo);
                if (!audible)
                {
                    continue;
                }

                float busGain = entry.Bus.Volume * entry.DuckGain;
                if (busGain <= 0.0f)
                {
                    continue;
                }

                float[] src = entry.ScratchBuffer;
                float[] dst = _buses[entry.ParentSlotIndex].ScratchBuffer;
                for (int i = 0; i < sampleCount; i++)
                {
                    dst[i] += src[i] * busGain;
                }
            }
        }

        // Process Master bus (slot 0), apply volume & soft-clipping tanh brickwall limiter.
        ref BusEntry masterEntry = ref _buses[0];
        Span<float> masterSpan = masterEntry.ScratchBuffer.AsSpan(0, sampleCount);
        masterEntry.Bus.ProcessEffects(masterSpan, sampleRate);

        float masterGain = masterEntry.Bus.Muted ? 0.0f : masterEntry.Bus.Volume;
        double sumSq = 0.0;
        for (int i = 0; i < sampleCount; i++)
        {
            float sample = SoftLimit(masterSpan[i] * masterGain);
            interleavedStereo[i] = sample;
            sumSq += sample * sample;
        }

        masterEntry.Bus.CurrentRmsLevel = MathF.Sqrt((float)(sumSq / sampleCount));
    }

    private void RenderActiveVoices(int frameCount, int outputSampleRate)
    {
        for (int v = 0; v < _voices.Length; v++)
        {
            ref VoiceState voice = ref _voices[v];
            if (!voice.Active || voice.PcmBuffer is null)
            {
                continue;
            }

            float leftGain;
            float rightGain;
            float dopplerPitch;
            float occlusionCutoffHz;

            if (voice.Spatial)
            {
                SpatialAudioResult spatial;
                if (_listenerCount == 1)
                {
                    spatial = SpatialAudioCalculator.Compute(
                        _listenerPosition,
                        _listenerRotation,
                        _listenerVelocity,
                        voice.Position,
                        voice.Velocity,
                        voice.MinDistance,
                        voice.MaxDistance,
                        voice.Attenuation,
                        voice.Occlusion);
                }
                else
                {
                    AudioListener listener = _listeners[voice.ListenerIndex];
                    Quaternion inverseRotation = Quaternion.Conjugate(listener.Rotation);
                    Vector3 localPosition = AudioListenerSelector.ToListenerSpace(listener, voice.Position);
                    Vector3 localVelocity = Vector3.Transform(voice.Velocity, inverseRotation);
                    spatial = SpatialAudioCalculator.Compute(
                        Vector3.Zero,
                        Quaternion.Identity,
                        Vector3.Zero,
                        localPosition,
                        localVelocity,
                        voice.MinDistance,
                        voice.MaxDistance,
                        voice.Attenuation,
                        voice.Occlusion);
                }

                leftGain = spatial.LeftGain * voice.Volume;
                rightGain = spatial.RightGain * voice.Volume;
                dopplerPitch = spatial.DopplerPitchScale;
                occlusionCutoffHz = spatial.OcclusionCutoffHz;
            }
            else
            {
                leftGain = voice.Volume;
                rightGain = voice.Volume;
                dopplerPitch = 1.0f;
                occlusionCutoffHz = SpatialAudioCalculator.ComputeOcclusionCutoffHz(voice.Occlusion);
            }

            double step = ((double)voice.SourceSampleRate / outputSampleRate) * Math.Clamp(voice.Pitch * dopplerPitch, 0.1f, 8.0f);
            bool useOcclusionFilter = voice.Occlusion > 0.001f;
            float lpfAlpha = useOcclusionFilter
                ? 1.0f - MathF.Exp(-2.0f * MathF.PI * occlusionCutoffHz / outputSampleRate)
                : 1.0f;

            float[] pcm = voice.PcmBuffer;
            int pcmFrames = voice.PcmFrameCount;
            int channels = voice.SourceChannels;
            bool loop = voice.Loop;
            double pos = voice.FramePosition;
            float filterL = voice.FilterStateL;
            float filterR = voice.FilterStateR;
            float[] targetBusBuf = _buses[voice.BusSlotIndex].ScratchBuffer;

            for (int f = 0; f < frameCount; f++)
            {
                if (pos >= pcmFrames)
                {
                    if (loop)
                    {
                        pos %= pcmFrames;
                    }
                    else
                    {
                        voice.Active = false;
                        voice.Generation = NextGeneration(voice.Generation);
                        _activeVoiceCount--;
                        break;
                    }
                }

                int idx0 = (int)pos;
                float frac = (float)(pos - idx0);
                int idx1 = idx0 + 1;
                if (idx1 >= pcmFrames)
                {
                    idx1 = loop ? 0 : pcmFrames - 1;
                }

                float sL;
                float sR;
                if (channels == 1)
                {
                    float sample = pcm[idx0] + (pcm[idx1] - pcm[idx0]) * frac;
                    sL = sample;
                    sR = sample;
                }
                else
                {
                    int o0 = idx0 << 1;
                    int o1 = idx1 << 1;
                    sL = pcm[o0] + (pcm[o1] - pcm[o0]) * frac;
                    sR = pcm[o0 + 1] + (pcm[o1 + 1] - pcm[o0 + 1]) * frac;
                }

                if (useOcclusionFilter)
                {
                    filterL += lpfAlpha * (sL - filterL);
                    filterR += lpfAlpha * (sR - filterR);
                    sL = filterL;
                    sR = filterR;
                }

                int outIdx = f << 1;
                targetBusBuf[outIdx] += sL * leftGain;
                targetBusBuf[outIdx + 1] += sR * rightGain;
                pos += step;
            }

            voice.FramePosition = pos;
            voice.FilterStateL = filterL;
            voice.FilterStateR = filterR;
        }
    }

    private AudioBus RegisterBuiltInBus(AudioBusId id, string name, AudioBusId parentId, int parentSlot, int depth)
    {
        if (_busCount == _buses.Length)
        {
            Array.Resize(ref _buses, _buses.Length * 2);
        }

        int slot = _busCount++;
        var bus = new AudioBus(id, name, parentId);
        _buses[slot] = new BusEntry
        {
            Bus = bus,
            ParentSlotIndex = parentSlot,
            Depth = depth,
            ScratchBuffer = new float[DefaultInitialScratchFrames * 2],
            DuckGain = 1.0f,
        };

        _busSlotById[id.Value] = slot;
        if (depth > _maxBusDepth)
        {
            _maxBusDepth = depth;
        }

        return bus;
    }

    private int AcquireVoiceSlot(AudioVoicePriority incomingPriority, out bool stolen)
    {
        for (int i = 0; i < _voices.Length; i++)
        {
            if (!_voices[i].Active)
            {
                stolen = false;
                return i;
            }
        }

        int victimIndex = -1;
        AudioVoicePriority lowestPriority = AudioVoicePriority.Critical;
        ulong oldestSeq = ulong.MaxValue;

        for (int i = 0; i < _voices.Length; i++)
        {
            AudioVoicePriority prio = _voices[i].Priority;
            ulong seq = _voices[i].Sequence;

            if (victimIndex < 0 || prio < lowestPriority || (prio == lowestPriority && seq < oldestSeq))
            {
                victimIndex = i;
                lowestPriority = prio;
                oldestSeq = seq;
            }
        }

        if (victimIndex < 0)
        {
            stolen = false;
            return -1;
        }

        // Never steal a Critical voice on behalf of a lower-priority incoming voice.
        if (lowestPriority == AudioVoicePriority.Critical && incomingPriority < AudioVoicePriority.Critical)
        {
            stolen = false;
            return -1;
        }

        stolen = true;
        return victimIndex;
    }

    private bool TryResolveVoiceSlot(VoiceHandle voice, out int slotIndex)
    {
        if (!voice.IsValid)
        {
            slotIndex = -1;
            return false;
        }

        int idx = voice.SlotIndex;
        if ((uint)idx >= (uint)_voices.Length)
        {
            slotIndex = -1;
            return false;
        }

        ref VoiceState slot = ref _voices[idx];
        if (!slot.Active || slot.Generation != voice.Generation)
        {
            slotIndex = -1;
            return false;
        }

        slotIndex = idx;
        return true;
    }

    private static float SoftLimit(float sample)
    {
        float abs = MathF.Abs(sample);
        if (abs <= LimiterKnee)
        {
            return sample;
        }

        float limited = LimiterKnee + LimiterHeadroom * MathF.Tanh((abs - LimiterKnee) / LimiterHeadroom);
        return sample < 0.0f ? -limited : limited;
    }

    private static float ComputeRms(ReadOnlySpan<float> samples)
    {
        if (samples.IsEmpty)
        {
            return 0.0f;
        }

        double sumSq = 0.0;
        for (int i = 0; i < samples.Length; i++)
        {
            float s = samples[i];
            sumSq += s * s;
        }

        return MathF.Sqrt((float)(sumSq / samples.Length));
    }

    private static ushort NextGeneration(ushort current)
    {
        ushort next = (ushort)(current + 1);
        return next == 0 ? (ushort)1 : next;
    }
}
