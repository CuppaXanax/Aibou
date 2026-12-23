namespace Aibou.Shaders;

/// <summary>
/// Describes an entry point of a shader produced by the Aibou shader generator.
/// </summary>
/// <param name="Name">The entry point name, identical in HLSL and WGSL.</param>
/// <param name="Stage">The pipeline stage of the entry point.</param>
/// <param name="ThreadGroupSizeX">The thread group size along X for compute entry points; otherwise, 0.</param>
/// <param name="ThreadGroupSizeY">The thread group size along Y for compute entry points; otherwise, 0.</param>
/// <param name="ThreadGroupSizeZ">The thread group size along Z for compute entry points; otherwise, 0.</param>
/// <param name="RequiredFeatures">Semantic shader capabilities required by this entry point.</param>
/// <param name="AssetId">The stable contract identity of this entry point.</param>
/// <param name="FallbackEntryId">The stable identity of the next explicitly declared fallback, if any.</param>
public sealed record GeneratedShaderEntry(
    string Name,
    ShaderStageKind Stage,
    int ThreadGroupSizeX = 0,
    int ThreadGroupSizeY = 0,
    int ThreadGroupSizeZ = 0,
    ShaderFeature RequiredFeatures = ShaderFeature.None,
    string AssetId = "",
    string? FallbackEntryId = null);
