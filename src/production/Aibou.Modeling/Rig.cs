// Adapted from Anime Pilot models/bones.ts, rig.ts and kit.ts (MIT).
using System.Numerics;
using Aibou.Content.Assets;

namespace Aibou.Modeling;

/// <summary>Parent-first rest joints in model coordinates.</summary>
public sealed class Rig
{
    private readonly List<SkeletonJoint> joints = [];
    private readonly List<Vector3> origins = [];
    private readonly Dictionary<string, int> ids = new(StringComparer.Ordinal);

    /// <summary>Looks up an existing joint by name.</summary>
    public int this[string name] => ids[name];

    /// <summary>Adds a rest joint after its parent and returns its palette index.</summary>
    public int Add(string name, Vector3 position, int parent = -1)
    {
        if (parent < -1 || parent >= joints.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(parent));
        }
        int id = joints.Count;
        ids.Add(name, id);
        joints.Add(new()
        {
            Name = name,
            ParentIndex = parent,
            InverseBindMatrix = Matrix4x4.CreateTranslation(-position),
            RestLocalTransform = new(parent < 0 ? position : position - origins[parent], Quaternion.Identity, Vector3.One)
        });
        origins.Add(position);
        return id;
    }

    /// <summary>Creates an engine skeleton containing the current hierarchy.</summary>
    public AibouSkeleton Skeleton(string name, int head = -1) =>
        new() { Name = name, Joints = [.. joints], HeadBoneIndex = head };

    /// <summary>Writes the four strongest distinct influences, normalized. Repeated joints accumulate.</summary>
    public void Bind(ref AibouVertex vertex, params ReadOnlySpan<(int Joint, float Weight)> weights)
    {
        Span<float> shares = joints.Count <= 256 ? stackalloc float[joints.Count] : new float[joints.Count];
        shares.Clear();
        foreach ((int id, float weight) in weights)
        {
            if ((uint)id >= shares.Length || weight < 0 || !float.IsFinite(weight))
            {
                throw new ArgumentOutOfRangeException(nameof(weights));
            }
            shares[id] += weight;
        }
        const int InlineInfluences = 4;
        Span<uint> selected = stackalloc uint[InlineInfluences];
        Vector4 result = default;
        float total = 0;
        for (int slot = 0; slot < InlineInfluences; slot++)
        {
            selected[slot] = 0;
            for (int i = 0; i < shares.Length; i++)
            {
                if (shares[i] > result[slot])
                {
                    selected[slot] = (uint)i;
                    result[slot] = shares[i];
                }
            }
            if (result[slot] > 0)
            {
                shares[(int)selected[slot]] = 0;
                total += result[slot];
            }
        }
        if (!(total > 0 && float.IsFinite(total)))
        {
            throw new ArgumentException("At least one finite positive joint weight is required.", nameof(weights));
        }
        vertex.BoneIndex0 = selected[0];
        vertex.BoneIndex1 = selected[1];
        vertex.BoneIndex2 = selected[2];
        vertex.BoneIndex3 = selected[3];
        vertex.BoneWeights = result / total;
    }
}
