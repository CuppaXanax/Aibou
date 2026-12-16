namespace Aibou.Animation.Vector;

/// <summary>Interpolated stroke dash-offset animation track.</summary>
public sealed class VectorDashOffsetTrack
{
    private readonly VectorDashOffsetKeyframe[] _keys;

    /// <summary>Creates a time-ordered track of finite dash offsets.</summary>
    public VectorDashOffsetTrack(ReadOnlySpan<VectorDashOffsetKeyframe> keys)
    {
        if (keys.IsEmpty)
        {
            throw new ArgumentException("At least one dash-offset keyframe is required.", nameof(keys));
        }

        _keys = keys.ToArray();
        for (int i = 0; i < _keys.Length; i++)
        {
            VectorDashOffsetKeyframe key = _keys[i];
            if (!float.IsFinite(key.Time) || key.Time < 0 ||
                i > 0 && key.Time <= _keys[i - 1].Time ||
                !float.IsFinite(key.Offset))
            {
                throw new ArgumentException("Dash-offset keys need finite, ordered times and offsets.", nameof(keys));
            }
        }
    }

    /// <summary>Samples a dash phase without allocating.</summary>
    public float Sample(float time)
    {
        if (!float.IsFinite(time))
        {
            throw new ArgumentOutOfRangeException(nameof(time));
        }

        if (time <= _keys[0].Time || _keys.Length == 1)
        {
            return _keys[0].Offset;
        }

        int last = _keys.Length - 1;
        if (time >= _keys[last].Time)
        {
            return _keys[last].Offset;
        }

        int low = 0, high = last;
        while (low + 1 < high)
        {
            int middle = low + ((high - low) >> 1);
            if (_keys[middle].Time <= time)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        VectorDashOffsetKeyframe a = _keys[low], b = _keys[high];
        float amount = (time - a.Time) / (b.Time - a.Time);
        return float.Lerp(a.Offset, b.Offset, amount);
    }
}
