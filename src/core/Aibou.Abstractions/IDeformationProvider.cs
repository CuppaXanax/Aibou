using System.Numerics;
using Aibou.Core.Math;

namespace Aibou.Abstractions;

/// <summary>
/// Supplies evaluated current-frame and previous-frame skinning matrices, morph weights, and local bounds for active deformation handles.
/// </summary>
public interface IDeformationProvider
{
    /// <summary>Attempts to get deformation.</summary>
    bool TryGetDeformation(DeformationHandle handle, out DeformationFrameData data);
}
