using Aibou.Core.Deformation;

namespace Aibou.World.Components;

/// <summary>
/// Associates an active <see cref="DeformationHandle"/> with an entity so rendering systems can consume its evaluated skeletal pose and morph weights.
/// </summary>
public struct AnimatorData
{
    /// <summary>The handle.</summary>
    public DeformationHandle Handle;

    /// <summary>Initializes a new instance of <see cref="AnimatorData"/>.</summary>
    public AnimatorData(DeformationHandle handle)
    {
        Handle = handle;
    }
}
