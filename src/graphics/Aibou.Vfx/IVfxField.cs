using System.Numerics;

namespace Aibou.Vfx;

/// <summary>A spatial data source sampled by CPU particle modules.</summary>
public interface IVfxField<out T>
{
    /// <summary>Sample a world position at the start of a simulation tick, in seconds.</summary>
    T Sample(Vector3 position, float time);
}
