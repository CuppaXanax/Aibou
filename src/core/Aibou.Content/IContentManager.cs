using System.Collections.Concurrent;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core.Hosting;
using Aibou.Core.Memory;

namespace Aibou.Content;

public interface IContentManager
{
    Task<AssetHandle<AibouModel>> LoadModelAsync(string uri, CancellationToken cancellationToken = default);
    Task<AssetHandle<AibouMaterial>> LoadMaterialAsync(string uri, CancellationToken cancellationToken = default);
    Task<AssetHandle<AibouTexture>> LoadTextureAsync(string uri, CancellationToken cancellationToken = default);
    bool TryGetModel(AssetHandle<AibouModel> handle, out AibouModel? model);
    bool TryGetMesh(AssetHandle<AibouMesh> handle, out AibouMesh? mesh);
    bool TryGetMaterial(AssetHandle<AibouMaterial> handle, out AibouMaterial? material);
    bool TryGetTexture(AssetHandle<AibouTexture> handle, out AibouTexture? texture);
    bool TryGetSkeleton(AssetHandle<AibouSkeleton> handle, out AibouSkeleton? skeleton);
    bool TryGetAnimationClip(AssetHandle<AibouAnimationClip> handle, out AibouAnimationClip? clip);
    AssetHandle<AibouMesh> RegisterMesh(AibouMesh mesh);
    AssetHandle<AibouMaterial> RegisterMaterial(AibouMaterial material);
    AssetHandle<AibouTexture> RegisterTexture(AibouTexture texture);
    bool TryDequeueUpload(out GpuUploadTicket ticket);
    int LoadedModelCount { get; }
    int EvictUnused(long targetBytesToFree);
}
