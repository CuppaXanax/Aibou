using Aibou.Core.Deformation;

namespace Aibou.Rendering.Outdoors;

/// <summary>Register as the renderer's deformation provider, optionally forwarding other handles to animation.</summary>
public sealed class TerrainWind : IDeformationProvider
{
    internal static readonly DeformationHandle Handle = new(uint.MaxValue);
    private readonly IDeformationProvider? _fallback;
    private const int WaveComponents = 2;
    private readonly float[] _current = new float[WaveComponents];
    private readonly float[] _previous = new float[WaveComponents];
    private ulong _version;

    /// <summary>Reserves deformation handle uint.MaxValue for the shared traveling wave.</summary>
    public TerrainWind(IDeformationProvider? fallback = null) => _fallback = fallback;

    /// <summary>Advance once per frame, before rendering. Phase is in radians, strength in [0, 1].</summary>
    public void Advance(double phase, float strength = 1)
    {
        if (!double.IsFinite(phase))
        {
            throw new ArgumentOutOfRangeException(nameof(phase));
        }
        if (!(strength >= 0 && strength <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(strength));
        }
        _current.CopyTo(_previous, 0);
        _current[0] = strength * (float)Math.Cos(phase);
        _current[1] = strength * (float)Math.Sin(phase);
        _version++;
    }

    /// <inheritdoc />
    public bool TryGetDeformation(DeformationHandle handle, out DeformationFrameData data)
    {
        if (handle == Handle)
        {
            data = new([], [], _current, _previous, default, _version);
            return true;
        }
        data = default;
        return _fallback is not null && _fallback.TryGetDeformation(handle, out data);
    }
}
