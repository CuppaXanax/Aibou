namespace Aibou.Rendering.Materials;

internal static class MaterialTextureSlotMetadata
{
    private static readonly MaterialTextureSlotInfo[] Slots =
    [
        new(MaterialTextureSlot.BaseColor, "BaseColor", null, "BaseTex", "baseColorTex", "AibouSampleBaseColorTexture", null),
        new(MaterialTextureSlot.Normal, "Normal", null, "NormalTex", "normalTex", "AibouSampleNormalTexture", "AIBOU_NORMAL_MAP"),
        new(MaterialTextureSlot.Emissive, "Emissive", null, "EmissiveTex", "emissiveTex", "AibouSampleEmissiveTexture", "AIBOU_EMISSIVE"),
        new(MaterialTextureSlot.MetalRough, "MetalRough", "MetallicRoughness", "MetalRoughTex", "metalRoughTex", "AibouSampleMetalRoughTexture", "AIBOU_METAL_ROUGH_TEX"),
        new(MaterialTextureSlot.Ramp, "Ramp", null, "RampTex", "rampTex", "AibouSampleRampTexture", null),
        new(MaterialTextureSlot.Ilm, "Ilm", null, "IlmTex", "ilmTex", "AibouSampleIlmTexture", null),
        new(MaterialTextureSlot.SdfFace, "SdfFace", null, "SdfFaceTex", "sdfFaceTex", "AibouSampleSdfFaceTexture", null),
        new(MaterialTextureSlot.Custom0, "Custom0", null, "CustomTex0", "custom0Tex", "AibouSampleCustom0Texture", null)
    ];

    internal static int Count => Slots.Length;

    internal static MaterialTextureSlotInfo Get(MaterialTextureSlot slot) => Slots[(int)slot];

    internal static bool TryMatch(string name, out MaterialTextureSlot slot)
    {
        foreach (MaterialTextureSlotInfo info in Slots)
        {
            if (string.Equals(name, info.Name, StringComparison.OrdinalIgnoreCase) ||
                (info.Alias is not null && string.Equals(name, info.Alias, StringComparison.OrdinalIgnoreCase)))
            {
                slot = info.Slot;
                return true;
            }
        }
        slot = default;
        return false;
    }
}
