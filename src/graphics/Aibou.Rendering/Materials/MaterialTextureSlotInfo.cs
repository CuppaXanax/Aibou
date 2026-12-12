namespace Aibou.Rendering.Materials;

internal readonly record struct MaterialTextureSlotInfo(
    MaterialTextureSlot Slot,
    string Name,
    string? Alias,
    string IndexFieldName,
    string WgslBindingName,
    string WgslSampleHelper,
    string? FeatureGateDefine);
