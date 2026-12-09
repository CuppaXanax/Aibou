using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Abstractions;

/// <summary>
/// Explicit contract consumed by the renderer (and future RT BLAS refitters) to obtain
/// current and previous frame pose/morph data without owning animation state.
/// </summary>
public interface IDeformationProvider
{
    bool TryGetDeformation(DeformationHandle handle, out DeformationFrameData data);
}
