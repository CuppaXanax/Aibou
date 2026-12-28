using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Aibou.Shaders.Generator
{
    /// <summary>
    /// Describes a generated shader entry point.
    /// </summary>
    internal sealed record EntryInfo(
        string Name,
        int Stage,
        int X,
        int Y,
        int Z,
        int RequiredFeatures,
        string AssetId = "",
        string? FallbackEntryId = null);

    internal sealed record EntryArtifactInfo(
        int Language,
        string Source,
        string LogicalPath,
        string? Profile,
        string Fingerprint,
        string EntryId,
        EquatableArray<BindingInfo> Bindings,
        EquatableArray<ShaderSourceReference> SourceReferences = default);

    internal sealed record ShaderSourceReference(string Marker, string ModuleType, string PropertyName);

    internal static class ShaderArtifactFingerprint
    {
        public static string Compute(int language, string? profile, string source, System.Collections.Generic.IEnumerable<string> entryIds)
        {
            string input = "AibouShaderArtifact/v1\0" +
                language.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\0" +
                (profile ?? string.Empty) + "\0" +
                string.Join("\0", entryIds.OrderBy(id => id, System.StringComparer.Ordinal)) + "\0" +
                source;
            using SHA256 sha = SHA256.Create();
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(input));
            var result = new StringBuilder("sha256:");
            foreach (byte value in hash)
            {
                result.Append(value.ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
            }

            return result.ToString();
        }
    }

    internal sealed record ProgramInfo(
        string AssetId,
        string Name,
        int Kind,
        EquatableArray<string> EntryNames,
        bool IsInferred = false);

    internal sealed record SurfaceInfo(
        string AssetId,
        string Name,
        int Family,
        EquatableArray<string> ProgramNames,
        EquatableArray<SurfacePassInfo> Passes,
        int LayoutVersion = 1,
        EquatableArray<SurfaceParameterInfo> Parameters = default);

    internal sealed record SurfacePassInfo(int Pass, string ProgramName);
    internal sealed record SurfaceParameterInfo(string Name, int Row, bool IsVector, float X, float Y, float Z, float W);

    internal sealed record BindingSetterInfo(
        string Name,
        string Type,
        uint Group,
        uint Binding,
        int SetterKind,
        int RHIKind,
        int SamplerType,
        uint ByteSize,
        bool IsPrivatePayload = false);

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
        EquatableArray<string> StableIds = default,
        EquatableArray<EntryArtifactInfo> EntryArtifacts = default,
        EquatableArray<BindingSetterInfo> BindingSetters = default,
        bool HasRHIBindings = false,
        bool HasRenderScene = false,
        bool HasAibouMaterial = false,
        EquatableArray<ShaderSourceReference> HlslSourceReferences = default,
        EquatableArray<ShaderSourceReference> WgslSourceReferences = default);
}
