using System.Numerics;
using Aibou.Core.Time;

namespace Aibou.Animation.Curves;

/// <summary>
/// Zero-allocation playback cursor for an <see cref="AnimationTimeline"/> supporting clamp, loop, and ping-pong
/// wrap modes, ordered <see cref="AnimationCue"/> firing across wrap boundaries, and hot-path indexed track sampling.
/// </summary>
public sealed class TimelinePlayer
{
    private bool _hasFiredStartCues;
    private int _pingPongDirection = 1;
    private FrameWaitQueue? _waits;
    /// <summary>Gets the current playback take, incremented on every reset or seek.</summary>
    public ulong Generation { get; private set; }

    /// <summary>Resumes on the next matching crossing in either direction, or cancels when this take retires.</summary>
    public ValueTask WaitForCueAsync(string cueName, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(cueName);
        return (_waits ??= new()).Add(FrameWaitQueue.Phase.Cue, Generation, ct, cue: cueName);
    }

    private void Retire()
    {
        ulong old = Generation++;
        _waits?.Drain(FrameWaitQueue.Phase.Cue, old, retire: true);
    }

    /// <summary>Gets the <see cref="AnimationTimeline"/> driven by this player.</summary>
    public AnimationTimeline Timeline { get; }

    /// <summary>Gets the current playback time in seconds.</summary>
    public float CurrentTime { get; private set; }

    /// <summary>Gets or sets the playback speed multiplier (negative values play in reverse).</summary>
    public float Speed { get; set; } = 1f;

    /// <summary>Gets or sets a value indicating whether the player advances when <see cref="Advance"/> is called.</summary>
    public bool IsPlaying { get; set; } = true;

    /// <summary>Gets a value indicating whether a <see cref="CurveWrapMode.Clamp"/> timeline has reached its end boundary.</summary>
    public bool IsFinished { get; private set; }

    /// <summary>Initializes a new <see cref="TimelinePlayer"/> for <paramref name="timeline"/>.</summary>
    /// <param name="timeline">Timeline to play.</param>
    public TimelinePlayer(AnimationTimeline timeline)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        Timeline = timeline;
    }

    /// <summary>Starts or resumes playback.</summary>
    public void Play()
    {
        if (IsFinished)
        {
            Seek(Speed >= 0f ? 0f : Timeline.Duration);
        }

        IsPlaying = true;
    }

    /// <summary>Pauses playback at <see cref="CurrentTime"/>.</summary>
    public void Pause() => IsPlaying = false;

    /// <summary>Resets playback time to <c>0</c>, clears <see cref="IsFinished"/>, and keeps playback active.</summary>
    public void Reset()
    {
        Retire();
        CurrentTime = 0f;
        IsFinished = false;
        IsPlaying = true;
        _hasFiredStartCues = false;
        _pingPongDirection = 1;
    }

    /// <summary>Seeks directly to <paramref name="time"/> without firing intermediate cues.</summary>
    /// <param name="time">Target playback time in seconds.</param>
    public void Seek(float time)
    {
        Retire();
        float duration = Timeline.Duration;
        if (duration <= 1e-6f)
        {
            CurrentTime = 0f;
            IsFinished = false;
            _hasFiredStartCues = false;
            _pingPongDirection = 1;
            return;
        }

        CurrentTime = Timeline.WrapMode switch
        {
            CurveWrapMode.Loop => CurveMath.WrapLoop(time, duration),
            CurveWrapMode.PingPong => CurveMath.WrapPingPong(time, duration),
            _ => Math.Clamp(time, 0f, duration),
        };

        IsFinished = Timeline.WrapMode == CurveWrapMode.Clamp &&
            ((Speed >= 0f && CurrentTime >= duration) || (Speed < 0f && CurrentTime <= 0f));
        _hasFiredStartCues = CurrentTime > 0f && CurrentTime < duration;
        _pingPongDirection = 1;
    }

    /// <summary>
    /// Advances playback by <paramref name="deltaTime"/> seconds, firing any <see cref="AnimationCue"/> events
    /// crossed during this step (including wrap-around boundaries) with zero managed allocations.
    /// </summary>
    /// <param name="deltaTime">Elapsed frame time in seconds.</param>
    /// <param name="onCueFired">Optional callback invoked for each crossed cue in playback order.</param>
    public void Advance(float deltaTime, Action<AnimationCue>? onCueFired = null)
    {
        _waits?.Drain(FrameWaitQueue.Phase.Cue, Generation);
        if (!IsPlaying || IsFinished || deltaTime <= 0f || Speed == 0f)
        {
            return;
        }

        float duration = Timeline.Duration;
        if (duration <= 1e-6f)
        {
            if (!_hasFiredStartCues)
            {
                _hasFiredStartCues = true;
                FireCuesForward(0f, 0f, inclusiveFrom: true, onCueFired);
            }

            if (Timeline.WrapMode == CurveWrapMode.Clamp)
            {
                IsFinished = true;
                IsPlaying = false;
            }

            return;
        }

        float step = deltaTime * Speed;
        switch (Timeline.WrapMode)
        {
            case CurveWrapMode.Loop:
                AdvanceLoop(step, duration, onCueFired);
                break;

            case CurveWrapMode.PingPong:
                AdvancePingPong(step, duration, onCueFired);
                break;

            default:
                AdvanceClamp(step, duration, onCueFired);
                break;
        }
    }

    /// <summary>Attempts to resolve a <see cref="FloatCurve"/> track index for zero-overhead indexed sampling.</summary>
    public bool TryGetFloatTrackIndex(string trackName, out int trackIndex) =>
        Timeline.TryGetFloatTrackIndex(trackName, out trackIndex);

    /// <summary>Attempts to resolve a <see cref="Vector2Curve"/> track index for zero-overhead indexed sampling.</summary>
    public bool TryGetVector2TrackIndex(string trackName, out int trackIndex) =>
        Timeline.TryGetVector2TrackIndex(trackName, out trackIndex);

    /// <summary>Attempts to resolve a <see cref="Vector3Curve"/> track index for zero-overhead indexed sampling.</summary>
    public bool TryGetVector3TrackIndex(string trackName, out int trackIndex) =>
        Timeline.TryGetVector3TrackIndex(trackName, out trackIndex);

    /// <summary>Attempts to resolve a <see cref="Vector4Curve"/> track index for zero-overhead indexed sampling.</summary>
    public bool TryGetVector4TrackIndex(string trackName, out int trackIndex) =>
        Timeline.TryGetVector4TrackIndex(trackName, out trackIndex);

    /// <summary>Attempts to resolve a <see cref="QuaternionCurve"/> track index for zero-overhead indexed sampling.</summary>
    public bool TryGetQuaternionTrackIndex(string trackName, out int trackIndex) =>
        Timeline.TryGetQuaternionTrackIndex(trackName, out trackIndex);

    /// <summary>Samples a <see cref="FloatCurve"/> track by index at <see cref="CurrentTime"/> with zero allocations.</summary>
    public float SampleFloat(int trackIndex) => Timeline.SampleFloat(trackIndex, CurrentTime);

    /// <summary>Samples a <see cref="Vector2Curve"/> track by index at <see cref="CurrentTime"/> with zero allocations.</summary>
    public Vector2 SampleVector2(int trackIndex) => Timeline.SampleVector2(trackIndex, CurrentTime);

    /// <summary>Samples a <see cref="Vector3Curve"/> track by index at <see cref="CurrentTime"/> with zero allocations.</summary>
    public Vector3 SampleVector3(int trackIndex) => Timeline.SampleVector3(trackIndex, CurrentTime);

    /// <summary>Samples a <see cref="Vector4Curve"/> track by index at <see cref="CurrentTime"/> with zero allocations.</summary>
    public Vector4 SampleVector4(int trackIndex) => Timeline.SampleVector4(trackIndex, CurrentTime);

    /// <summary>Samples a <see cref="QuaternionCurve"/> track by index at <see cref="CurrentTime"/> with zero allocations.</summary>
    public Quaternion SampleQuaternion(int trackIndex) => Timeline.SampleQuaternion(trackIndex, CurrentTime);

    /// <summary>Attempts to sample a named <see cref="FloatCurve"/> track at <see cref="CurrentTime"/>.</summary>
    public bool TrySampleFloat(string trackName, out float value) =>
        Timeline.TrySampleFloat(trackName, CurrentTime, out value);

    /// <summary>Attempts to sample a named <see cref="Vector2Curve"/> track at <see cref="CurrentTime"/>.</summary>
    public bool TrySampleVector2(string trackName, out Vector2 value) =>
        Timeline.TrySampleVector2(trackName, CurrentTime, out value);

    /// <summary>Attempts to sample a named <see cref="Vector3Curve"/> track at <see cref="CurrentTime"/>.</summary>
    public bool TrySampleVector3(string trackName, out Vector3 value) =>
        Timeline.TrySampleVector3(trackName, CurrentTime, out value);

    /// <summary>Attempts to sample a named <see cref="Vector4Curve"/> track at <see cref="CurrentTime"/>.</summary>
    public bool TrySampleVector4(string trackName, out Vector4 value) =>
        Timeline.TrySampleVector4(trackName, CurrentTime, out value);

    /// <summary>Attempts to sample a named <see cref="QuaternionCurve"/> track at <see cref="CurrentTime"/>.</summary>
    public bool TrySampleQuaternion(string trackName, out Quaternion value) =>
        Timeline.TrySampleQuaternion(trackName, CurrentTime, out value);

    private void AdvanceClamp(float step, float duration, Action<AnimationCue>? onCueFired)
    {
        float prev = CurrentTime;
        float target = prev + step;

        if (step > 0f)
        {
            bool inclusiveStart = !_hasFiredStartCues && prev <= 0f;
            _hasFiredStartCues = true;

            if (target >= duration)
            {
                FireCuesForward(prev, duration, inclusiveStart, onCueFired);
                CurrentTime = duration;
                IsFinished = true;
                IsPlaying = false;
            }
            else
            {
                FireCuesForward(prev, target, inclusiveStart, onCueFired);
                CurrentTime = target;
            }
        }
        else
        {
            bool inclusiveEnd = !_hasFiredStartCues && prev >= duration;
            _hasFiredStartCues = true;

            if (target <= 0f)
            {
                FireCuesBackward(prev, 0f, inclusiveEnd, onCueFired);
                CurrentTime = 0f;
                IsFinished = true;
                IsPlaying = false;
            }
            else
            {
                FireCuesBackward(prev, target, inclusiveEnd, onCueFired);
                CurrentTime = target;
            }
        }
    }

    private void AdvanceLoop(float step, float duration, Action<AnimationCue>? onCueFired)
    {
        float pos = CurrentTime;

        if (step > 0f)
        {
            float remaining = step;
            bool inclusiveStart = !_hasFiredStartCues && pos <= 0f;
            _hasFiredStartCues = true;

            while (remaining > 0f)
            {
                float toEnd = duration - pos;
                if (remaining < toEnd)
                {
                    float next = pos + remaining;
                    FireCuesForward(pos, next, inclusiveStart, onCueFired);
                    pos = next;
                    remaining = 0f;
                }
                else
                {
                    FireCuesForward(pos, duration, inclusiveStart, onCueFired);
                    remaining -= toEnd;
                    pos = 0f;
                    if (remaining > 0f)
                    {
                        inclusiveStart = true;
                    }
                    else
                    {
                        _hasFiredStartCues = false;
                    }
                }
            }
        }
        else
        {
            float remaining = -step;
            bool inclusiveEnd = !_hasFiredStartCues && pos >= duration;
            _hasFiredStartCues = true;

            while (remaining > 0f)
            {
                float toStart = pos;
                if (remaining < toStart)
                {
                    float next = pos - remaining;
                    FireCuesBackward(pos, next, inclusiveEnd, onCueFired);
                    pos = next;
                    remaining = 0f;
                }
                else
                {
                    FireCuesBackward(pos, 0f, inclusiveEnd, onCueFired);
                    remaining -= toStart;
                    pos = duration;
                    if (remaining > 0f)
                    {
                        inclusiveEnd = true;
                    }
                    else
                    {
                        _hasFiredStartCues = false;
                    }
                }
            }
        }

        CurrentTime = pos;
    }

    private void AdvancePingPong(float step, float duration, Action<AnimationCue>? onCueFired)
    {
        float pos = CurrentTime;
        float remaining = MathF.Abs(step);
        int dir = step >= 0f ? _pingPongDirection : -_pingPongDirection;
        bool inclusiveStart = !_hasFiredStartCues && pos <= 0f && dir > 0;
        bool inclusiveEnd = !_hasFiredStartCues && pos >= duration && dir < 0;
        _hasFiredStartCues = true;

        while (remaining > 0f)
        {
            if (dir > 0)
            {
                float toEnd = duration - pos;
                if (remaining < toEnd)
                {
                    float next = pos + remaining;
                    FireCuesForward(pos, next, inclusiveStart, onCueFired);
                    pos = next;
                    remaining = 0f;
                }
                else
                {
                    FireCuesForward(pos, duration, inclusiveStart, onCueFired);
                    remaining -= toEnd;
                    pos = duration;
                    dir = -1;
                    _pingPongDirection = -_pingPongDirection;
                    inclusiveStart = false;
                    inclusiveEnd = false;
                }
            }
            else
            {
                float toStart = pos;
                if (remaining < toStart)
                {
                    float next = pos - remaining;
                    FireCuesBackward(pos, next, inclusiveEnd, onCueFired);
                    pos = next;
                    remaining = 0f;
                }
                else
                {
                    FireCuesBackward(pos, 0f, inclusiveEnd, onCueFired);
                    remaining -= toStart;
                    pos = 0f;
                    dir = 1;
                    _pingPongDirection = -_pingPongDirection;
                    inclusiveStart = false;
                    inclusiveEnd = false;
                }
            }
        }

        CurrentTime = pos;
    }

    private void FireCuesForward(float from, float to, bool inclusiveFrom, Action<AnimationCue>? onCueFired)
    {
        if (onCueFired is null && _waits is null)
        {
            return;
        }

        ReadOnlySpan<AnimationCue> cues = Timeline.Cues;
        for (int i = 0; i < cues.Length; i++)
        {
            float t = cues[i].Time;
            if (t > to)
            {
                break;
            }

            if (inclusiveFrom ? t >= from : t > from)
            {
                _waits?.Drain(FrameWaitQueue.Phase.Cue, Generation, cues[i].Name);
                onCueFired?.Invoke(cues[i]);
            }
        }
    }

    private void FireCuesBackward(float from, float to, bool inclusiveFrom, Action<AnimationCue>? onCueFired)
    {
        if (onCueFired is null && _waits is null)
        {
            return;
        }

        ReadOnlySpan<AnimationCue> cues = Timeline.Cues;
        for (int i = cues.Length - 1; i >= 0; i--)
        {
            float t = cues[i].Time;
            if (t < to)
            {
                break;
            }

            if (inclusiveFrom ? t <= from : t < from)
            {
                _waits?.Drain(FrameWaitQueue.Phase.Cue, Generation, cues[i].Name);
                onCueFired?.Invoke(cues[i]);
            }
        }
    }
}
