using Aibou.Core.Reload;

namespace Aibou.Content;

internal sealed class ContentInvalidationService
{
    private readonly ContentDependencyTracker _dependencies;
    private readonly ContentAssetStore _assets;

    internal ContentInvalidationService(ContentDependencyTracker dependencies, ContentAssetStore assets) =>
        (_dependencies, _assets) = (dependencies, assets);

    internal void NotifyTextureDependents(
        uint textureId,
        Action<AssetChange> onChange,
        ref HashSet<uint>? notifiedMaterials,
        ref HashSet<uint>? notifiedModels)
    {
        var dependents = _dependencies.GetTextureDependents(textureId);
        foreach (uint materialId in dependents.Materials)
        {
            notifiedMaterials ??= [];
            if (notifiedMaterials.Add(materialId) && _assets.Materials.TryGetValue(materialId, out var material))
            {
                onChange(new AssetChange(AssetKind.Material, materialId, material.Version, material.Uri));
                NotifyMaterialDependents(materialId, onChange, ref notifiedModels);
            }
        }

        foreach (uint modelId in dependents.Models)
        {
            notifiedModels ??= [];
            if (notifiedModels.Add(modelId) && _assets.Models.TryGetValue(modelId, out var model))
            {
                onChange(new AssetChange(AssetKind.Model, modelId, model.Version, model.Uri));
            }
        }
    }

    internal void NotifyMaterialDependents(uint materialId, Action<AssetChange> onChange, ref HashSet<uint>? notifiedModels) =>
        NotifyModels(_dependencies.GetMaterialDependents(materialId), onChange, ref notifiedModels);

    internal void NotifyMeshDependents(uint meshId, Action<AssetChange> onChange, ref HashSet<uint>? notifiedModels) =>
        NotifyModels(_dependencies.GetMeshDependents(meshId), onChange, ref notifiedModels);

    private void NotifyModels(uint[] ids, Action<AssetChange> onChange, ref HashSet<uint>? notifiedModels)
    {
        foreach (uint modelId in ids)
        {
            notifiedModels ??= [];
            if (notifiedModels.Add(modelId) && _assets.Models.TryGetValue(modelId, out var model))
            {
                onChange(new AssetChange(AssetKind.Model, modelId, model.Version, model.Uri));
            }
        }
    }
}
