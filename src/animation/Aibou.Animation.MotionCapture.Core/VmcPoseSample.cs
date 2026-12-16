using System.Numerics;

namespace Aibou.Animation.MotionCapture;

/// <summary>A validated VMC transform referring to its UTF-8 name in the original OSC packet.</summary>
public readonly record struct VmcPoseSample(
    VmcPoseKind Kind,
    int NameOffset,
    int NameByteLength,
    Vector3 Position,
    Quaternion Rotation,
    Vector3 Scale,
    Vector3 Offset,
    float Value)
{
    /// <summary>Returns the original packet's UTF-8 name bytes; the packet must be the one passed to the decoder.</summary>
    public ReadOnlySpan<byte> GetNameBytes(ReadOnlySpan<byte> packet)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(NameOffset);
        ArgumentOutOfRangeException.ThrowIfNegative(NameByteLength);
        if (NameOffset > packet.Length - NameByteLength)
        {
            throw new ArgumentException("The OSC packet does not contain this decoded name.", nameof(packet));
        }

        return packet.Slice(NameOffset, NameByteLength);
    }
}
