using System.Numerics;
using Aibou.Rendering.Rays;

namespace Aibou.Rendering.Reference;

// Explicit fields avoid process-randomized HashCode, padding and object identities in resume keys.
internal struct PathFingerprint()
{
    internal ulong Value { get; private set; } = 14695981039346656037UL;

    internal void Add(uint word) => Value = unchecked((Value ^ word) * 1099511628211UL);

    internal void Add(ulong value)
    {
        Add((uint)value);
        Add((uint)(value >> 32));
    }

    internal void Add(float value) => Add(BitConverter.SingleToUInt32Bits(value));

    internal void Add(Vector3 value)
    {
        Add(value.X);
        Add(value.Y);
        Add(value.Z);
    }

    internal void Add(in RayVertex vertex)
    {
        Add(vertex.Position);
        Add(vertex.Normal);
        Add(vertex.Tangent.X);
        Add(vertex.Tangent.Y);
        Add(vertex.Tangent.Z);
        Add(vertex.Tangent.W);
        Add(vertex.TexCoord.X);
        Add(vertex.TexCoord.Y);
        Add(vertex.Color.X);
        Add(vertex.Color.Y);
        Add(vertex.Color.Z);
        Add(vertex.Color.W);
    }
}
