using System.Collections.Concurrent;
using Aibou.Content.Assets;

namespace Aibou.Content;

internal sealed class ContentAssetStore
{
    private uint _nextId;

    internal ConcurrentDictionary<uint, AssetSlot<AibouModel>> Models { get; } = new();
    internal ConcurrentDictionary<uint, AssetSlot<AibouMesh>> Meshes { get; } = new();
    internal ConcurrentDictionary<uint, AssetSlot<AibouMaterial>> Materials { get; } = new();
    internal ConcurrentDictionary<uint, MaterialFallbackParameters> MaterialFallbacks { get; } = new();
    internal ConcurrentDictionary<uint, AssetSlot<AibouTexture>> Textures { get; } = new();
    internal ConcurrentDictionary<uint, AssetSlot<AibouSkeleton>> Skeletons { get; } = new();
    internal ConcurrentDictionary<uint, AssetSlot<AibouAnimationClip>> Clips { get; } = new();

    internal uint NextId() => Interlocked.Increment(ref _nextId);
}
