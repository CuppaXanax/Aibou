using System.Numerics;

namespace Aibou.Animation.Vector;


/// <summary>Evaluated global transforms indexed by bone name.</summary>
public sealed class VectorRigPose
{
    private readonly object _owner;
    private readonly Dictionary<string, VectorTransform2D> _transforms;

    internal VectorRigPose(object owner, int capacity)
    {
        _owner = owner;
        _transforms = new Dictionary<string, VectorTransform2D>(capacity, StringComparer.Ordinal);
    }

    internal bool BelongsTo(object owner) => ReferenceEquals(_owner, owner);
    internal void Clear() => _transforms.Clear();
    internal void Set(string name, VectorTransform2D transform) => _transforms[name] = transform;

    /// <summary>Attempts to get a bone's global transform.</summary>
    public bool TryGetTransform(string boneName, out VectorTransform2D transform) =>
        _transforms.TryGetValue(boneName, out transform);
}

