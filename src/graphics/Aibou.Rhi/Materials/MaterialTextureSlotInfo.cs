namespace Aibou.Rhi.Materials;

/// <summary>
/// Describes a material texture binding consumed by shader graph emitters.
/// </summary>
public readonly record struct MaterialTextureSlotInfo
{
    internal MaterialTextureSlotInfo(
        MaterialTextureSlot slot, string name, string? alias, string indexFieldName,
        string wgslBindingName, string wgslSampleHelper, string? featureGateDefine)
    {
        Slot = slot;
        Name = name;
        Alias = alias;
        IndexFieldName = indexFieldName;
        WgslBindingName = wgslBindingName;
        WgslSampleHelper = wgslSampleHelper;
        FeatureGateDefine = featureGateDefine;
    }

    /// <summary>Gets the material texture slot.</summary>
    public MaterialTextureSlot Slot { get; }
    /// <summary>Gets the slot's parameter name.</summary>
    public string Name { get; }
    /// <summary>Gets an alternative parameter name, when one exists.</summary>
    public string? Alias { get; }
    /// <summary>Gets the shader constant field holding the texture index.</summary>
    public string IndexFieldName { get; }
    /// <summary>Gets the WebGPU texture binding name.</summary>
    public string WgslBindingName { get; }
    /// <summary>Gets the WebGPU sampling helper name.</summary>
    public string WgslSampleHelper { get; }
    /// <summary>Gets the feature define controlling this slot, when applicable.</summary>
    public string? FeatureGateDefine { get; }
}
