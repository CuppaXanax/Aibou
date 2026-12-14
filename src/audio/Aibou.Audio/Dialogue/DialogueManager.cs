using Aibou.Audio.Mixing;

namespace Aibou.Audio.Dialogue;

/// <summary>
/// Coordinates voice-acting dialogue playback on <see cref="AudioBusId.Voice"/>, enforcing queuing and
/// interruption policies while driving a real-time <see cref="VoiceEnvelopeFollower"/> for lip-sync animation.
/// </summary>
public sealed class DialogueManager
{
    private readonly IAudioDevice? _audioDevice;
    private readonly VoiceEnvelopeFollower _envelopeFollower;
    private readonly DialogueCue[] _queue;
    private int _queueHead;
    private int _queueCount;

    private DialogueCue _activeCue;
    private float _elapsedSeconds;

    /// <summary>
    /// Gets the logical mixing bus used for dialogue playback (<see cref="AudioBusId.Voice"/>).
    /// </summary>
    public static AudioBusId Bus => AudioBusId.Voice;

    /// <summary>
    /// Gets the identifier of the currently speaking dialogue line, or <see langword="null"/> when idle.
    /// </summary>
    public string? ActiveLineId { get; private set; }

    /// <summary>
    /// Gets the priority of the currently speaking dialogue line.
    /// </summary>
    public int ActivePriority { get; private set; }

    /// <summary>
    /// Gets the active playback voice handle returned by the audio device, if any.
    /// </summary>
    public VoiceHandle ActiveVoice { get; private set; }

    /// <summary>
    /// Gets a value indicating whether a dialogue line is currently playing.
    /// </summary>
    public bool IsSpeaking { get; private set; }

    /// <summary>
    /// Gets the current smoothed lip-sync mouth openness in <c>[0, 1]</c>.
    /// </summary>
    public float CurrentMouthOpen => _envelopeFollower.MouthOpen;

    /// <summary>
    /// Gets the current smoothed voice RMS level in <c>[0, 1]</c>.
    /// </summary>
    public float CurrentLevel => _envelopeFollower.Level;

    /// <summary>
    /// Gets the number of dialogue cues currently waiting in the queue.
    /// </summary>
    public int QueuedCount => _queueCount;

    /// <summary>
    /// Gets the underlying real-time voice envelope follower used for lip-sync analysis.
    /// </summary>
    public VoiceEnvelopeFollower EnvelopeFollower => _envelopeFollower;

    /// <summary>
    /// Initializes a new instance of the <see cref="DialogueManager"/> class.
    /// </summary>
    /// <param name="audioDevice">Optional audio device used to trigger and stop dialogue voices.</param>
    /// <param name="envelopeFollower">Optional custom voice envelope follower; a default instance is created if omitted.</param>
    /// <param name="maxQueueCapacity">Fixed ring-buffer capacity for queued dialogue cues.</param>
    public DialogueManager(
        IAudioDevice? audioDevice = null,
        VoiceEnvelopeFollower? envelopeFollower = null,
        int maxQueueCapacity = 32)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxQueueCapacity, 0);

        _audioDevice = audioDevice;
        _envelopeFollower = envelopeFollower ?? new VoiceEnvelopeFollower();
        _queue = new DialogueCue[maxQueueCapacity];
    }

    /// <summary>
    /// Submits a dialogue cue according to its <see cref="DialogueCue.InterruptPolicy"/> with zero steady-state allocations.
    /// </summary>
    /// <param name="cue">Dialogue cue to play or enqueue.</param>
    /// <returns><see langword="true"/> if the cue started immediately or was queued; <see langword="false"/> if the queue is full.</returns>
    public bool Enqueue(in DialogueCue cue)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cue.LineId);

        if (!IsSpeaking)
        {
            StartCue(in cue);
            return true;
        }

        switch (cue.InterruptPolicy)
        {
            case DialogueInterruptPolicy.InterruptAll:
                StopActiveVoiceOnly();
                StartCue(in cue);
                return true;

            case DialogueInterruptPolicy.InterruptLowerPriority:
                if (cue.Priority > ActivePriority)
                {
                    StopActiveVoiceOnly();
                    StartCue(in cue);
                    return true;
                }

                return TryPushQueue(in cue);

            case DialogueInterruptPolicy.Queue:
            default:
                return TryPushQueue(in cue);
        }
    }

    /// <summary>
    /// Stops the currently playing dialogue line and immediately starts the next queued cue, if one is waiting.
    /// </summary>
    public void StopCurrent()
    {
        if (!IsSpeaking)
        {
            return;
        }

        StopActiveVoiceOnly();
        AdvanceQueueOrIdle();
    }

    /// <summary>
    /// Stops any active dialogue, clears all queued cues, and resets the lip-sync envelope follower.
    /// </summary>
    public void Clear()
    {
        StopActiveVoiceOnly();
        Array.Clear(_queue);
        _queueHead = 0;
        _queueCount = 0;
        ActiveLineId = null;
        ActivePriority = 0;
        IsSpeaking = false;
        _elapsedSeconds = 0.0f;
        _envelopeFollower.Reset();
    }

    /// <summary>
    /// Advances active dialogue timing, promotes queued cues when the current line finishes, and updates
    /// the real-time <see cref="VoiceEnvelopeFollower"/> for lip-sync animation.
    /// </summary>
    /// <param name="deltaSeconds">Elapsed frame time in seconds.</param>
    /// <param name="voiceAudioSamples">Optional voice PCM samples captured during this frame for lip-sync envelope tracking.</param>
    /// <param name="sampleRate">Sample rate of <paramref name="voiceAudioSamples"/> in Hertz.</param>
    public void Update(float deltaSeconds, ReadOnlySpan<float> voiceAudioSamples = default, int sampleRate = 48000)
    {
        if (IsSpeaking)
        {
            if (deltaSeconds > 0.0f)
            {
                _elapsedSeconds += deltaSeconds;
            }

            if (_activeCue.DurationSeconds > 0.0f && _elapsedSeconds >= _activeCue.DurationSeconds)
            {
                StopActiveVoiceOnly();
                AdvanceQueueOrIdle();
            }
        }

        if (IsSpeaking && !voiceAudioSamples.IsEmpty)
        {
            _envelopeFollower.Process(voiceAudioSamples, sampleRate);
        }
        else if (deltaSeconds > 0.0f)
        {
            _envelopeFollower.DecaySilence(deltaSeconds);
        }
    }

    private void StartCue(in DialogueCue cue)
    {
        _activeCue = cue;
        ActiveLineId = cue.LineId;
        ActivePriority = cue.Priority;
        IsSpeaking = true;
        _elapsedSeconds = 0.0f;

        if (_audioDevice is not null && cue.Sound.IsValid)
        {
            AudioPlayParams playParams = AudioPlayParams.Default;
            ActiveVoice = _audioDevice.Play(cue.Sound, in playParams);
        }
        else
        {
            ActiveVoice = VoiceHandle.Invalid;
        }
    }

    private void StopActiveVoiceOnly()
    {
        if (_audioDevice is not null && ActiveVoice.IsValid)
        {
            _audioDevice.Stop(ActiveVoice);
        }

        ActiveVoice = VoiceHandle.Invalid;
    }

    private void AdvanceQueueOrIdle()
    {
        if (_queueCount > 0)
        {
            DialogueCue next = _queue[_queueHead];
            _queue[_queueHead] = default;
            _queueHead = (_queueHead + 1) % _queue.Length;
            _queueCount--;
            StartCue(in next);
        }
        else
        {
            _activeCue = default;
            ActiveLineId = null;
            ActivePriority = 0;
            IsSpeaking = false;
            _elapsedSeconds = 0.0f;
        }
    }

    private bool TryPushQueue(in DialogueCue cue)
    {
        if (_queueCount >= _queue.Length)
        {
            return false;
        }

        int tail = (_queueHead + _queueCount) % _queue.Length;
        _queue[tail] = cue;
        _queueCount++;
        return true;
    }
}
