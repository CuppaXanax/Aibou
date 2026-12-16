using System.Runtime.CompilerServices;

namespace Aibou.Animation.Curves;

internal static class CurveMath
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float WrapTime(float time, float startTime, float endTime, CurveWrapMode preWrap, CurveWrapMode postWrap)
    {
        float span = endTime - startTime;
        if (span <= 1e-6f)
        {
            return startTime;
        }

        if (time <= startTime)
        {
            return preWrap switch
            {
                CurveWrapMode.Loop => startTime + WrapLoop(time - startTime, span),
                CurveWrapMode.PingPong => startTime + WrapPingPong(time - startTime, span),
                _ => startTime,
            };
        }

        if (time >= endTime)
        {
            return postWrap switch
            {
                CurveWrapMode.Loop => startTime + WrapLoop(time - startTime, span),
                CurveWrapMode.PingPong => startTime + WrapPingPong(time - startTime, span),
                _ => endTime,
            };
        }

        return time;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float WrapLoop(float relativeTime, float span)
    {
        float wrapped = relativeTime - (MathF.Floor(relativeTime / span) * span);
        if (wrapped < 0f)
        {
            wrapped += span;
        }
        else if (wrapped >= span)
        {
            wrapped = 0f;
        }

        return wrapped;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float WrapPingPong(float relativeTime, float span)
    {
        float doubleSpan = span * 2f;
        float cycle = relativeTime - (MathF.Floor(relativeTime / doubleSpan) * doubleSpan);
        if (cycle < 0f)
        {
            cycle += doubleSpan;
        }

        float wrapped = cycle <= span ? cycle : doubleSpan - cycle;
        return Math.Clamp(wrapped, 0f, span);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int FindSegmentIndex<T>(Keyframe<T>[] keys, int count, float wrappedTime)
        where T : unmanaged
    {
        int lo = 0;
        int hi = count - 1;
        while (lo + 1 < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (keys[mid].Time <= wrappedTime)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        return lo;
    }

    public static void InsertSorted<T>(ref Keyframe<T>[] keys, ref int count, Keyframe<T> key)
        where T : unmanaged
    {
        if (count == keys.Length)
        {
            int newCapacity = keys.Length == 0 ? 4 : keys.Length * 2;
            Array.Resize(ref keys, newCapacity);
        }

        int insertIndex = count;
        if (count > 0 && key.Time < keys[count - 1].Time)
        {
            int lo = 0;
            int hi = count;
            while (lo < hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (keys[mid].Time <= key.Time)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid;
                }
            }

            insertIndex = lo;
            Array.Copy(keys, insertIndex, keys, insertIndex + 1, count - insertIndex);
        }

        keys[insertIndex] = key;
        count++;
    }

    public static void SortByTime<T>(Keyframe<T>[] keys, int count)
        where T : unmanaged
    {
        for (int i = 1; i < count; i++)
        {
            Keyframe<T> current = keys[i];
            int j = i - 1;
            while (j >= 0 && keys[j].Time > current.Time)
            {
                keys[j + 1] = keys[j];
                j--;
            }

            keys[j + 1] = current;
        }
    }
}
