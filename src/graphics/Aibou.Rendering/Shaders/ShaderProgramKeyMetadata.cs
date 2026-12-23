namespace Aibou.Rendering.Shaders;

internal sealed record ShaderProgramKeyMetadata(
    string ProgramIdentity,
    string LayoutFingerprint,
    int SchemaVersion,
    string? HlslDependencyFingerprint,
    string? WgslDependencyFingerprint);
