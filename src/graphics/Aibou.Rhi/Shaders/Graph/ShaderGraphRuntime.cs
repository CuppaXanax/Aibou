namespace Aibou.Rhi.Shaders.Graph;

/// <summary>Runtime helpers for loading bounded shader graph assets without executing game-authored construction code.</summary>
public static class ShaderGraphRuntime
{
    /// <summary>Loads and reconstructs a graph asset from its serialized representation.</summary>
    public static ShaderGraphAsset Load(string serializedAsset) => ShaderGraphAssetCodec.Deserialize(serializedAsset);

    /// <summary>Gets the already validated graph reconstructed as part of the asset load.</summary>
    public static ShaderGraph Reconstruct(ShaderGraphAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        return asset.Graph;
    }
}
