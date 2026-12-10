using JoltPhysicsSharp;

namespace Aibou.Plugin.Jolt;

/// <summary>
/// Reusable Jolt <see cref="ObjectLayerFilter"/> filtering 16 logical collision layers by bitmask without per-call allocations.
/// </summary>
internal sealed class JoltRaycastObjectLayerFilter : ObjectLayerFilter
{
    private uint _layerMask = uint.MaxValue;

    public void Configure(uint layerMask) => _layerMask = layerMask == 0 ? uint.MaxValue : layerMask;

    protected override bool ShouldCollide(ObjectLayer layer)
    {
        int logicalLayer = (int)(layer.Value >> 1);
        return (_layerMask & (1u << logicalLayer)) != 0;
    }
}
