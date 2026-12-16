using Aibou.Networking;

namespace Aibou.World.Networking;

internal static class ReplicationScopePolicy
{
    public static int FilterCandidates(
        Span<int> candidates,
        int candidateCount,
        ReadOnlySpan<bool> active,
        ReadOnlySpan<bool> pendingDestroy,
        ReadOnlySpan<NetInterestPolicy> policies,
        ReadOnlySpan<NetConnectionId> owners,
        ReadOnlySpan<uint> teamMasks,
        NetConnectionId connectionId,
        uint connectionTeamMask,
        ReadOnlySpan<int> ownerOnly,
        int ownerOnlyCount)
    {
        int filteredCount = 0;
        for (int i = 0; i < candidateCount; i++)
        {
            int netIndex = candidates[i];
            if (!active[netIndex] || pendingDestroy[netIndex])
            {
                continue;
            }

            NetInterestPolicy policy = policies[netIndex];
            if (policy == NetInterestPolicy.OwnerOnly &&
                (!owners[netIndex].IsValid || owners[netIndex] != connectionId))
            {
                continue;
            }

            if (policy == NetInterestPolicy.TeamMask &&
                (connectionTeamMask & teamMasks[netIndex]) == 0u)
            {
                continue;
            }

            candidates[filteredCount++] = netIndex;
        }

        for (int i = 0; i < ownerOnlyCount && filteredCount < candidates.Length; i++)
        {
            int netIndex = ownerOnly[i];
            if (owners[netIndex] != connectionId)
            {
                continue;
            }

            bool alreadyPresent = false;
            for (int j = 0; j < filteredCount; j++)
            {
                if (candidates[j] == netIndex)
                {
                    alreadyPresent = true;
                    break;
                }
            }

            if (!alreadyPresent)
            {
                candidates[filteredCount++] = netIndex;
            }
        }

        return filteredCount;
    }
}
