using System.Collections.Concurrent;
using Aibou.Content.Assets;
using Aibou.Content.Importers;
using Aibou.Core.Hosting;
using Aibou.Core.Memory;

namespace Aibou.Content;

/// <summary>Defines the contract for content manager operations.</summary>
public interface IContentManager
{
    /// <summary>Performs the load model async operation.</summary>
    Task<AssetHandle<AibouModel>> LoadModelAsync(string uri, CancellationToken cancellationToken = default);
    /// <summary>Performs the load material async operation.</summary>
    Task<AssetHandle<AibouMaterial>> LoadMaterialAsync(string uri, CancellationToken cancellationToken = default);
    /// <summary>Performs the load texture async operation.</summary>
    Task<AssetHandle<AibouTexture>> LoadTextureAsync(string uri, CancellationToken cancellationToken = default);
    /// <summary>Attempts to get model.</summary>
    bool TryGetModel(AssetHandle<AibouModel> handle, out AibouModel? model);
    /// <summary>Attempts to get mesh.</summary>
    bool TryGetMesh(AssetHandle<AibouMesh> handle, out AibouMesh? mesh);
    /// <summary>Attempts to get material.</summary>
    bool TryGetMaterial(AssetHandle<AibouMaterial> handle, out AibouMaterial? material);
    /// <summary>
    /// Gets the fallback root-constant parameters precomputed when a material was registered.
    /// </summary>
    /// <param name="handle">The material handle.</param>
    /// <param name="parameters">Receives the packed parameters.</param>
    /// <returns>Whether the material was found.</returns>
    bool TryGetMaterialFallback(AssetHandle<AibouMaterial> handle, out MaterialFallbackParameters parameters);
    /// <summary>Attempts to get texture.</summary>
    bool TryGetTexture(AssetHandle<AibouTexture> handle, out AibouTexture? texture);
    /// <summary>Attempts to get skeleton.</summary>
    bool TryGetSkeleton(AssetHandle<AibouSkeleton> handle, out AibouSkeleton? skeleton);
    /// <summary>Attempts to get animation clip.</summary>
    bool TryGetAnimationClip(AssetHandle<AibouAnimationClip> handle, out AibouAnimationClip? clip);
    /// <summary>Registers mesh.</summary>
    AssetHandle<AibouMesh> RegisterMesh(AibouMesh mesh);
    /// <summary>Registers material.</summary>
    AssetHandle<AibouMaterial> RegisterMaterial(AibouMaterial material);
    /// <summary>Registers texture.</summary>
    AssetHandle<AibouTexture> RegisterTexture(AibouTexture texture);
    /// <summary>Attempts to dequeue upload.</summary>
    bool TryDequeueUpload(out GpuUploadTicket ticket);
    /// <summary>Gets the loaded model count.</summary>
    int LoadedModelCount { get; }
    /// <summary>Performs the evict unused operation.</summary>
    int EvictUnused(long targetBytesToFree);
}
