namespace Aibou.Networking;

/// <summary>
/// Defines a bit-packable, unmanaged player input command for tick-stamped redundant transmission and deterministic client prediction.
/// </summary>
/// <typeparam name="TSelf">The implementing unmanaged input struct type.</typeparam>
public interface INetInputCommand<TSelf>
    where TSelf : unmanaged, INetInputCommand<TSelf>
{
    /// <summary>
    /// Serializes <paramref name="command"/> into <paramref name="writer"/> without allocating.
    /// </summary>
    static abstract void Write(ref NetBitWriter writer, in TSelf command);

    /// <summary>
    /// Attempts to deserialize a command from <paramref name="reader"/> without allocating or throwing.
    /// </summary>
    static abstract bool TryRead(ref NetBitReader reader, out TSelf command);
}
