namespace Aibou.Animation.Vector;

/// <summary>Interpolated path-trim animation track.</summary>
public sealed class VectorPathTrimTrack
{
    private readonly VectorPathTrimKeyframe[] _keys;

    /// <summary>Creates a time-ordered track of normalized trim ranges.</summary>
    public VectorPathTrimTrack(ReadOnlySpan<VectorPathTrimKeyframe> keys)
    {
        if (keys.IsEmpty)
        {
            throw new ArgumentException("At least one trim keyframe is required.", nameof(keys));
        }

        _keys = keys.ToArray();
        for (int i = 0; i < _keys.Length; i++)
        {
            VectorPathTrimKeyframe key = _keys[i];
            if (!float.IsFinite(key.Time) || key.Time < 0 ||
                i > 0 && key.Time <= _keys[i - 1].Time ||
                !float.IsFinite(key.Start) || key.Start is < 0 or > 1 ||
                !float.IsFinite(key.End) || key.End is < 0 or > 1 ||
                !float.IsFinite(key.Offset))
            {
                throw new ArgumentException("Trim keys need finite, ordered times, normalized start/end, and finite offsets.", nameof(keys));
            }
        }
    }

    /// <summary>Samples the trim range without allocating.</summary>
    public VectorPathTrimParameters Sample(float time)
    {
        if (!float.IsFinite(time))
        {
            throw new ArgumentOutOfRangeException(nameof(time));
        }

        if (time <= _keys[0].Time)
        {
            return ToParameters(_keys[0]);
        }

        int last = _keys.Length - 1;
        if (time >= _keys[last].Time)
        {
            return ToParameters(_keys[last]);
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

        VectorPathTrimKeyframe a = _keys[low], b = _keys[high];
        float amount = (time - a.Time) / (b.Time - a.Time);
        return new(
            float.Lerp(a.Start, b.Start, amount),
            float.Lerp(a.End, b.End, amount),
            float.Lerp(a.Offset, b.Offset, amount));
    }

    private static VectorPathTrimParameters ToParameters(VectorPathTrimKeyframe key) =>
        new(key.Start, key.End, key.Offset);
}
