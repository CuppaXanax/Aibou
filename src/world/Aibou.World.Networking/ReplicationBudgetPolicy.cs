using Aibou.Networking;

namespace Aibou.World.Networking;

internal static class ReplicationBudgetPolicy
{
    public static int EffectiveBits(int configuredBits) =>
        configuredBits > 0
            ? System.Math.Min(configuredBits, PacketBufferPool.SafePayloadBudget * 8)
            : PacketBufferPool.SafePayloadBudget * 8;

    public static int CandidateLimit(int dirtyCount, int effectiveBitBudget) =>
        System.Math.Min(dirtyCount, System.Math.Max(16, effectiveBitBudget / 48));
}
