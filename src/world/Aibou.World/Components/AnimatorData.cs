using Aibou.Abstractions;

namespace Aibou.World.Components;

/// <summary>
/// Associates an active <see cref="DeformationHandle"/> with an entity so rendering systems can consume its evaluated skeletal pose and morph weights.
/// </summary>
public struct AnimatorData
{
    public DeformationHandle Handle;

    public AnimatorData(DeformationHandle handle)
    {
        Handle = handle;
    }
}
