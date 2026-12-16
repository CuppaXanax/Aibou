using System.Collections.Concurrent;
using JoltPhysicsSharp;

namespace Aibou.Plugin.Jolt;

/// <summary>
/// Reusable Jolt <see cref="BodyFilter"/> configured per raycast without per-call heap allocations.
/// </summary>
internal sealed class JoltRaycastBodyFilter(ConcurrentDictionary<uint, bool> isSensorByBodyId) : BodyFilter
{
    private uint _ignoreBodyId0;
    private uint _ignoreBodyId1;
    private bool _includeSensors;

    public void Configure(uint ignoreBodyId0, uint ignoreBodyId1, bool includeSensors)
    {
        _ignoreBodyId0 = ignoreBodyId0;
        _ignoreBodyId1 = ignoreBodyId1;
        _includeSensors = includeSensors;
    }

    protected override bool ShouldCollide(BodyID bodyID)
    {
        uint id = bodyID.ID;
        if (id != 0 && (id == _ignoreBodyId0 || id == _ignoreBodyId1))
        {
            return false;
        }

        if (!_includeSensors && isSensorByBodyId.TryGetValue(id, out bool isSensor) && isSensor)
        {
            return false;
        }

        return true;
    }

    protected override bool ShouldCollideLocked(Body body)
    {
        uint id = body.ID.ID;
        if (id != 0 && (id == _ignoreBodyId0 || id == _ignoreBodyId1))
        {
            return false;
        }

        if (!_includeSensors && body.IsSensor)
        {
            return false;
        }

        return true;
    }
}
