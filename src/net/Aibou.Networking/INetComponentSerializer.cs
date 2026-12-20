namespace Aibou.Networking;

/// <summary>
/// Defines an AOT-safe, zero-reflection contract for quantizing, diffing, delta-encoding, and decoding an unmanaged replicated ECS component.
/// </summary>
/// <typeparam name="T">The unmanaged component type.</typeparam>
public interface INetComponentSerializer<T> where T : unmanaged
{
    /// <summary>
    /// Gets the stable canonical component type name used to compute the deterministic protocol hash.
    /// </summary>
    string TypeName { get; }

    /// <summary>
    /// Gets the number of independently tracked fields in this component (1..64).
    /// </summary>
    int FieldCount { get; }

    /// <summary>
    /// Quantizes <paramref name="source"/> into the canonical wire-equivalent representation <paramref name="quantized"/>.
    /// </summary>
    /// <param name="source">The raw component value read from the ECS table.</param>
    /// <param name="quantized">The quantized component value matching what a receiver decodes.</param>
    void Quantize(in T source, out T quantized);

    /// <summary>
    /// Computes a per-field bitmask indicating which quantized fields differ between <paramref name="current"/> and <paramref name="baseline"/>.
    /// </summary>
    /// <param name="current">The latest quantized component state.</param>
    /// <param name="baseline">The baseline quantized component state.</param>
    /// <returns>A bitmask where bit <c>i</c> is set if field <c>i</c> changed; 0 if identical.</returns>
    ulong ComputeChangeMask(in T current, in T baseline);

    /// <summary>
    /// Writes a delta-encoded component payload for the fields specified in <paramref name="changeMask"/>.
    /// </summary>
    /// <remarks>Each field subset must fit within <see cref="PacketBufferPool.SafePayloadBudget"/> bytes.
    /// Receivers may re-encode a subset when merging reordered packets; overflow rejects the update.</remarks>
    /// <param name="writer">The destination bit writer.</param>
    /// <param name="current">The latest quantized component state.</param>
    /// <param name="baseline">The baseline quantized component state.</param>
    /// <param name="changeMask">The non-zero field change mask to serialize.</param>
    void WriteDelta(ref NetBitWriter writer, in T current, in T baseline, ulong changeMask);

    /// <summary>
    /// Attempts to read a delta-encoded component payload on top of <paramref name="baseline"/> without throwing on malformed input.
    /// </summary>
    /// <param name="reader">The source bit reader.</param>
    /// <param name="baseline">The receiver's baseline component state.</param>
    /// <param name="result">When this method returns, contains the reconstructed quantized component state if successful.</param>
    /// <returns><see langword="true"/> if the delta was decoded cleanly; otherwise, <see langword="false"/>.</returns>
    bool TryReadDelta(ref NetBitReader reader, in T baseline, out T result);
}
