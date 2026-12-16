using JoltPhysicsSharp;

namespace Aibou.Plugin.Jolt;

/// <summary>
/// Reusable Jolt <see cref="BodyFilter"/> used during <see cref="CharacterVirtual.ExtendedUpdate"/> to exclude the character's inner body and any ignored pairs.
/// </summary>
internal sealed class JoltCharacterBodyFilter(JoltIgnoredPairSet ignoredPairs) : BodyFilter
{
    private uint _characterInnerBodyId;

    public void Configure(uint characterInnerBodyId) => _characterInnerBodyId = characterInnerBodyId;

    protected override bool ShouldCollide(BodyID bodyID)
    {
        uint id = bodyID.ID;
        if (id == _characterInnerBodyId)
        {
            return false;
        }

        if (_characterInnerBodyId != 0 && ignoredPairs.IsIgnored(_characterInnerBodyId, id))
        {
            return false;
        }

        return true;
    }

    protected override bool ShouldCollideLocked(Body body)
    {
        uint id = body.ID.ID;
        if (id == _characterInnerBodyId)
        {
            return false;
        }

        if (_characterInnerBodyId != 0 && ignoredPairs.IsIgnored(_characterInnerBodyId, id))
        {
            return false;
        }

        return true;
    }
}
