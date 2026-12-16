namespace Aibou.World.Networking;

internal static class ReplicationFrequencyPolicy
{
    public static bool IsPollDue(int frequency, bool hasPolled, uint lastPolledTick, uint currentTick) =>
        frequency <= 1 || !hasPolled || unchecked(currentTick - lastPolledTick) >= (uint)frequency;
}
