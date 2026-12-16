using System.Numerics;

namespace Aibou.Animation.Curves;

/// <summary>
/// Dimension-agnostic animation timeline holding named scalar, vector, and quaternion curve tracks alongside
/// time-sorted <see cref="AnimationCue"/> events for driving shader parameters, UI tweens, 2D transforms,
/// audio parameters, or 3D rigs with zero steady-state allocations.
/// </summary>
public sealed class AnimationTimeline
{
    private readonly List<FloatCurve> _floatTracks = [];
    private readonly Dictionary<string, int> _floatTrackIndices = new(StringComparer.Ordinal);

    private readonly List<Vector2Curve> _vector2Tracks = [];
    private readonly Dictionary<string, int> _vector2TrackIndices = new(StringComparer.Ordinal);

    private readonly List<Vector3Curve> _vector3Tracks = [];
    private readonly Dictionary<string, int> _vector3TrackIndices = new(StringComparer.Ordinal);

    private readonly List<Vector4Curve> _vector4Tracks = [];
    private readonly Dictionary<string, int> _vector4TrackIndices = new(StringComparer.Ordinal);

    private readonly List<QuaternionCurve> _quaternionTracks = [];
    private readonly Dictionary<string, int> _quaternionTrackIndices = new(StringComparer.Ordinal);

    private AnimationCue[] _cues = [];
    private int _cueCount;
    private float _explicitDuration = -1f;

    /// <summary>Gets or sets the wrap behavior used by <see cref="TimelinePlayer"/> when playback reaches the end of the timeline.</summary>
    public CurveWrapMode WrapMode { get; set; } = CurveWrapMode.Clamp;

    /// <summary>
    /// Gets or sets the total duration of the timeline in seconds. When unset (negative), returns the maximum
    /// duration across all registered tracks and cues.
    /// </summary>
    public float Duration
    {
        get => _explicitDuration >= 0f ? _explicitDuration : ComputeMaxDuration();
        set => _explicitDuration = value >= 0f ? value : -1f;
    }

    /// <summary>Gets the number of <see cref="FloatCurve"/> tracks in this timeline.</summary>
    public int FloatTrackCount => _floatTracks.Count;

    /// <summary>Gets the number of <see cref="Vector2Curve"/> tracks in this timeline.</summary>
    public int Vector2TrackCount => _vector2Tracks.Count;

    /// <summary>Gets the number of <see cref="Vector3Curve"/> tracks in this timeline.</summary>
    public int Vector3TrackCount => _vector3Tracks.Count;

    /// <summary>Gets the number of <see cref="Vector4Curve"/> tracks in this timeline.</summary>
    public int Vector4TrackCount => _vector4Tracks.Count;

    /// <summary>Gets the number of <see cref="QuaternionCurve"/> tracks in this timeline.</summary>
    public int QuaternionTrackCount => _quaternionTracks.Count;

    /// <summary>Gets the number of <see cref="AnimationCue"/> entries stored in this timeline.</summary>
    public int CueCount => _cueCount;

    /// <summary>Gets a read-only view of the time-sorted cues in this timeline.</summary>
    public ReadOnlySpan<AnimationCue> Cues => _cues.AsSpan(0, _cueCount);

    /// <summary>Adds or replaces a named <see cref="FloatCurve"/> track and returns its zero-based track index.</summary>
    /// <param name="name">Unique track name.</param>
    /// <param name="curve">Curve instance to register.</param>
    /// <returns>Zero-based track index for hot-path indexed sampling.</returns>
    public int AddFloatTrack(string name, FloatCurve curve)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(curve);

        if (_floatTrackIndices.TryGetValue(name, out int existingIndex))
        {
            _floatTracks[existingIndex] = curve;
            return existingIndex;
        }

        int index = _floatTracks.Count;
        _floatTracks.Add(curve);
        _floatTrackIndices[name] = index;
        return index;
    }

    /// <summary>Adds or replaces a named <see cref="Vector2Curve"/> track and returns its zero-based track index.</summary>
    /// <param name="name">Unique track name.</param>
    /// <param name="curve">Curve instance to register.</param>
    /// <returns>Zero-based track index for hot-path indexed sampling.</returns>
    public int AddVector2Track(string name, Vector2Curve curve)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(curve);

        if (_vector2TrackIndices.TryGetValue(name, out int existingIndex))
        {
            _vector2Tracks[existingIndex] = curve;
            return existingIndex;
        }

        int index = _vector2Tracks.Count;
        _vector2Tracks.Add(curve);
        _vector2TrackIndices[name] = index;
        return index;
    }

    /// <summary>Adds or replaces a named <see cref="Vector3Curve"/> track and returns its zero-based track index.</summary>
    /// <param name="name">Unique track name.</param>
    /// <param name="curve">Curve instance to register.</param>
    /// <returns>Zero-based track index for hot-path indexed sampling.</returns>
    public int AddVector3Track(string name, Vector3Curve curve)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(curve);

        if (_vector3TrackIndices.TryGetValue(name, out int existingIndex))
        {
            _vector3Tracks[existingIndex] = curve;
            return existingIndex;
        }

        int index = _vector3Tracks.Count;
        _vector3Tracks.Add(curve);
        _vector3TrackIndices[name] = index;
        return index;
    }

    /// <summary>Adds or replaces a named <see cref="Vector4Curve"/> track and returns its zero-based track index.</summary>
    /// <param name="name">Unique track name.</param>
    /// <param name="curve">Curve instance to register.</param>
    /// <returns>Zero-based track index for hot-path indexed sampling.</returns>
    public int AddVector4Track(string name, Vector4Curve curve)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(curve);

        if (_vector4TrackIndices.TryGetValue(name, out int existingIndex))
        {
            _vector4Tracks[existingIndex] = curve;
            return existingIndex;
        }

        int index = _vector4Tracks.Count;
        _vector4Tracks.Add(curve);
        _vector4TrackIndices[name] = index;
        return index;
    }

    /// <summary>Adds or replaces a named <see cref="QuaternionCurve"/> track and returns its zero-based track index.</summary>
    /// <param name="name">Unique track name.</param>
    /// <param name="curve">Curve instance to register.</param>
    /// <returns>Zero-based track index for hot-path indexed sampling.</returns>
    public int AddQuaternionTrack(string name, QuaternionCurve curve)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(curve);

        if (_quaternionTrackIndices.TryGetValue(name, out int existingIndex))
        {
            _quaternionTracks[existingIndex] = curve;
            return existingIndex;
        }

        int index = _quaternionTracks.Count;
        _quaternionTracks.Add(curve);
        _quaternionTrackIndices[name] = index;
        return index;
    }

    /// <summary>Attempts to resolve the zero-based index of a named <see cref="FloatCurve"/> track.</summary>
    public bool TryGetFloatTrackIndex(string trackName, out int trackIndex) =>
        _floatTrackIndices.TryGetValue(trackName, out trackIndex);

    /// <summary>Attempts to resolve the zero-based index of a named <see cref="Vector2Curve"/> track.</summary>
    public bool TryGetVector2TrackIndex(string trackName, out int trackIndex) =>
        _vector2TrackIndices.TryGetValue(trackName, out trackIndex);

    /// <summary>Attempts to resolve the zero-based index of a named <see cref="Vector3Curve"/> track.</summary>
    public bool TryGetVector3TrackIndex(string trackName, out int trackIndex) =>
        _vector3TrackIndices.TryGetValue(trackName, out trackIndex);

    /// <summary>Attempts to resolve the zero-based index of a named <see cref="Vector4Curve"/> track.</summary>
    public bool TryGetVector4TrackIndex(string trackName, out int trackIndex) =>
        _vector4TrackIndices.TryGetValue(trackName, out trackIndex);

    /// <summary>Attempts to resolve the zero-based index of a named <see cref="QuaternionCurve"/> track.</summary>
    public bool TryGetQuaternionTrackIndex(string trackName, out int trackIndex) =>
        _quaternionTrackIndices.TryGetValue(trackName, out trackIndex);

    /// <summary>Gets the <see cref="FloatCurve"/> track at <paramref name="trackIndex"/>.</summary>
    public FloatCurve GetFloatTrack(int trackIndex) => _floatTracks[trackIndex];

    /// <summary>Gets the <see cref="Vector2Curve"/> track at <paramref name="trackIndex"/>.</summary>
    public Vector2Curve GetVector2Track(int trackIndex) => _vector2Tracks[trackIndex];

    /// <summary>Gets the <see cref="Vector3Curve"/> track at <paramref name="trackIndex"/>.</summary>
    public Vector3Curve GetVector3Track(int trackIndex) => _vector3Tracks[trackIndex];

    /// <summary>Gets the <see cref="Vector4Curve"/> track at <paramref name="trackIndex"/>.</summary>
    public Vector4Curve GetVector4Track(int trackIndex) => _vector4Tracks[trackIndex];

    /// <summary>Gets the <see cref="QuaternionCurve"/> track at <paramref name="trackIndex"/>.</summary>
    public QuaternionCurve GetQuaternionTrack(int trackIndex) => _quaternionTracks[trackIndex];

    /// <summary>Samples a <see cref="FloatCurve"/> track by index at <paramref name="time"/> with zero allocations.</summary>
    public float SampleFloat(int trackIndex, float time) => _floatTracks[trackIndex].Evaluate(time);

    /// <summary>Samples a <see cref="Vector2Curve"/> track by index at <paramref name="time"/> with zero allocations.</summary>
    public Vector2 SampleVector2(int trackIndex, float time) => _vector2Tracks[trackIndex].Evaluate(time);

    /// <summary>Samples a <see cref="Vector3Curve"/> track by index at <paramref name="time"/> with zero allocations.</summary>
    public Vector3 SampleVector3(int trackIndex, float time) => _vector3Tracks[trackIndex].Evaluate(time);

    /// <summary>Samples a <see cref="Vector4Curve"/> track by index at <paramref name="time"/> with zero allocations.</summary>
    public Vector4 SampleVector4(int trackIndex, float time) => _vector4Tracks[trackIndex].Evaluate(time);

    /// <summary>Samples a <see cref="QuaternionCurve"/> track by index at <paramref name="time"/> with zero allocations.</summary>
    public Quaternion SampleQuaternion(int trackIndex, float time) => _quaternionTracks[trackIndex].Evaluate(time);

    /// <summary>Attempts to sample a named <see cref="FloatCurve"/> track at <paramref name="time"/>.</summary>
    public bool TrySampleFloat(string trackName, float time, out float value)
    {
        if (_floatTrackIndices.TryGetValue(trackName, out int index))
        {
            value = _floatTracks[index].Evaluate(time);
            return true;
        }

        value = 0f;
        return false;
    }

    /// <summary>Attempts to sample a named <see cref="Vector2Curve"/> track at <paramref name="time"/>.</summary>
    public bool TrySampleVector2(string trackName, float time, out Vector2 value)
    {
        if (_vector2TrackIndices.TryGetValue(trackName, out int index))
        {
            value = _vector2Tracks[index].Evaluate(time);
            return true;
        }

        value = Vector2.Zero;
        return false;
    }

    /// <summary>Attempts to sample a named <see cref="Vector3Curve"/> track at <paramref name="time"/>.</summary>
    public bool TrySampleVector3(string trackName, float time, out Vector3 value)
    {
        if (_vector3TrackIndices.TryGetValue(trackName, out int index))
        {
            value = _vector3Tracks[index].Evaluate(time);
            return true;
        }

        value = Vector3.Zero;
        return false;
    }

    /// <summary>Attempts to sample a named <see cref="Vector4Curve"/> track at <paramref name="time"/>.</summary>
    public bool TrySampleVector4(string trackName, float time, out Vector4 value)
    {
        if (_vector4TrackIndices.TryGetValue(trackName, out int index))
        {
            value = _vector4Tracks[index].Evaluate(time);
            return true;
        }

        value = Vector4.Zero;
        return false;
    }

    /// <summary>Attempts to sample a named <see cref="QuaternionCurve"/> track at <paramref name="time"/>.</summary>
    public bool TrySampleQuaternion(string trackName, float time, out Quaternion value)
    {
        if (_quaternionTrackIndices.TryGetValue(trackName, out int index))
        {
            value = _quaternionTracks[index].Evaluate(time);
            return true;
        }

        value = Quaternion.Identity;
        return false;
    }

    /// <summary>Adds a cue event while keeping all cues sorted by <see cref="AnimationCue.Time"/>.</summary>
    /// <param name="cue">Cue to insert.</param>
    public void AddCue(AnimationCue cue)
    {
        if (_cueCount == _cues.Length)
        {
            int newCapacity = _cues.Length == 0 ? 4 : _cues.Length * 2;
            Array.Resize(ref _cues, newCapacity);
        }

        int insertIndex = _cueCount;
        if (_cueCount > 0 && cue.Time < _cues[_cueCount - 1].Time)
        {
            int lo = 0;
            int hi = _cueCount;
            while (lo < hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (_cues[mid].Time <= cue.Time)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid;
                }
            }

            insertIndex = lo;
            Array.Copy(_cues, insertIndex, _cues, insertIndex + 1, _cueCount - insertIndex);
        }

        _cues[insertIndex] = cue;
        _cueCount++;
    }

    /// <summary>Adds a cue event while keeping all cues sorted by time.</summary>
    /// <param name="time">Cue trigger time in seconds.</param>
    /// <param name="name">Cue identifier name.</param>
    /// <param name="tag">Optional integer tag.</param>
    /// <param name="payload">Optional float payload.</param>
    public void AddCue(float time, string name, int tag = 0, float payload = 0f) =>
        AddCue(new AnimationCue(time, name, tag, payload));

    /// <summary>Removes all cue events from this timeline.</summary>
    public void ClearCues() => _cueCount = 0;

    private float ComputeMaxDuration()
    {
        float max = 0f;

        for (int i = 0; i < _floatTracks.Count; i++)
        {
            max = MathF.Max(max, _floatTracks[i].Duration);
        }

        for (int i = 0; i < _vector2Tracks.Count; i++)
        {
            max = MathF.Max(max, _vector2Tracks[i].Duration);
        }

        for (int i = 0; i < _vector3Tracks.Count; i++)
        {
            max = MathF.Max(max, _vector3Tracks[i].Duration);
        }

        for (int i = 0; i < _vector4Tracks.Count; i++)
        {
            max = MathF.Max(max, _vector4Tracks[i].Duration);
        }

        for (int i = 0; i < _quaternionTracks.Count; i++)
        {
            max = MathF.Max(max, _quaternionTracks[i].Duration);
        }

        if (_cueCount > 0)
        {
            max = MathF.Max(max, _cues[_cueCount - 1].Time);
        }

        return max;
    }
}
