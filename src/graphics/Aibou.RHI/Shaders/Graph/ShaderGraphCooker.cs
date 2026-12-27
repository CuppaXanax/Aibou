namespace Aibou.RHI.Shaders.Graph;

/// <summary>Compiles cookable graph assets using the same validated graph model consumed at runtime.</summary>
public static class ShaderGraphCooker
{
    /// <summary>Compiles a graph asset with the requested backend emitters.</summary>
    public static ShaderGraphCompilation Compile(ShaderGraphAsset asset, params IShaderGraphEmitter[] emitters)
    {
        ArgumentNullException.ThrowIfNull(asset);
        return ShaderGraphCompiler.Compile(asset.Graph, emitters);
    }

    /// <summary>Deserializes and compiles a serialized graph asset with the requested backend emitters.</summary>
    public static ShaderGraphCompilation Compile(string serializedAsset, params IShaderGraphEmitter[] emitters) =>
        Compile(ShaderGraphAssetCodec.Deserialize(serializedAsset), emitters);
}
