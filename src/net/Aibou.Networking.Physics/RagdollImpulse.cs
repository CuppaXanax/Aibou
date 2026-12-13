using System.Numerics;

namespace Aibou.Networking.Physics;

/// <summary>
/// Represents a compact replicated impulse event applied to a specific ragdoll limb (primarily used to drive mid-tier client active ragdolls).
/// </summary>
/// <param name="LimbIndex">The 0-based limb index (0..15).</param>
/// <param name="Impulse">The world-space impulse vector in newton-seconds.</param>
public readonly record struct RagdollImpulse(byte LimbIndex, Vector3 Impulse)
{
    private const float MaxImpulseMagnitude = 256f;
    private static readonly Vector3 MinImpulse = new(-MaxImpulseMagnitude);
    private static readonly Vector3 MaxImpulse = new(MaxImpulseMagnitude);

    /// <summary>
    /// Writes a compact 34-bit representation (4-bit limb index + 3×10-bit quantized impulse) into <paramref name="writer"/>.
    /// </summary>
    public static void Write(ref NetBitWriter writer, in RagdollImpulse impulse)
    {
        Vector3 vec = impulse.Impulse;
        writer.WriteBits((ulong)(impulse.LimbIndex & 0x0Fu), 4);
        writer.WriteQuantizedVector3(in vec, in MinImpulse, in MaxImpulse, 10);
    }

    /// <summary>
    /// Attempts to read a <see cref="RagdollImpulse"/> from <paramref name="reader"/>.
    /// </summary>
    public static bool TryRead(ref NetBitReader reader, out RagdollImpulse impulse)
    {
        if (!reader.TryReadBits(4, out ulong limbBits) ||
            !reader.TryReadQuantizedVector3(in MinImpulse, in MaxImpulse, 10, out Vector3 vec))
        {
            impulse = default;
            return false;
        }

        impulse = new RagdollImpulse((byte)limbBits, vec);
        return true;
    }
}
