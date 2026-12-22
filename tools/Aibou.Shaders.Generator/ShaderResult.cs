namespace Aibou.Shaders.Generator
{
    /// <summary>
    /// Describes a generated shader entry point.
    /// </summary>
    internal sealed record EntryInfo(string Name, int Stage, int X, int Y, int Z, int RequiredFeatures, string AssetId = "");

    internal sealed record ProgramInfo(
        string AssetId,
        string Name,
        int Kind,
        EquatableArray<string> EntryNames,
        bool IsInferred = false);

    internal sealed record SurfaceInfo(string AssetId, string Name, EquatableArray<string> ProgramNames);

    /// <summary>
    /// The cache-friendly result of translating one <c>[AibouShader]</c> class or <c>[ShaderModule]</c> source module.
    /// </summary>
    internal sealed record ShaderResult(
        string Namespace,
        string ClassName,
        string HintName,
        string ModuleName,
        int Targets,
        int RequiredFeatures,
        string? HlslPath,
        string? WgslPath,
        string? Hlsl,
        string? Wgsl,
        string MinimumHlslShaderModel,
        EquatableArray<EntryInfo> Entries,
        EquatableArray<BindingInfo> Bindings,
        EquatableArray<DiagnosticInfo> Diagnostics,
        bool CanEmit,
        bool ListInModules = true,
        string ContractJson = "",
        string ContractAssetId = "",
        EquatableArray<ProgramInfo> Programs = default,
        EquatableArray<SurfaceInfo> Surfaces = default,
        bool HasPass = false,
        EquatableArray<string> StableIds = default);
}
