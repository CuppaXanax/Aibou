namespace Aibou.RHI.Shaders.Graph;

/// <summary>Identifies a logical asset dependency of a shader graph.</summary>
public sealed class ShaderGraphDependency
{
    /// <summary>Creates a graph dependency.</summary>
    /// <param name="assetId">The stable ID of the referenced asset.</param>
    /// <param name="logicalPath">The referenced asset's logical content path.</param>
    /// <param name="parameterName">The texture parameter bound to this dependency, or <see langword="null"/> for a non-texture dependency.</param>
    public ShaderGraphDependency(string assetId, string logicalPath, string? parameterName = null)
    {
        AssetId = ShaderGraphAssetCodec.ValidateText(assetId, nameof(assetId), ShaderGraphAssetCodec.MaxIdentifierLength);
        LogicalPath = ShaderGraphAssetCodec.ValidateLogicalPath(logicalPath, nameof(logicalPath));
        ParameterName = parameterName is null
            ? null
            : ShaderGraphAssetCodec.ValidateText(parameterName, nameof(parameterName), ShaderGraphAssetCodec.MaxIdentifierLength);
    }

    /// <summary>Gets the referenced asset's stable ID.</summary>
    public string AssetId { get; }

    /// <summary>Gets the referenced asset's logical path.</summary>
    public string LogicalPath { get; }

    /// <summary>Gets the texture parameter name associated with this dependency, if any.</summary>
    public string? ParameterName { get; }
}
