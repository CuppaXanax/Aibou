using System.Security.Cryptography;
using System.Text;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Rendering.Shaders;

internal static class ShaderProgramContractResolver
{
    internal static GeneratedShaderEntry ResolveEntry(
        GeneratedShaderModule module,
        ShaderEntryReference reference)
    {
        ArgumentNullException.ThrowIfNull(module);
        ShaderContract contract = GetContract(module);
        ValidateContractId(contract, reference.ContractAssetId);

        ShaderContractEntry descriptor = contract.FindEntry(reference.EntryId.ToString("D"))
            ?? throw new InvalidOperationException(
                $"Shader contract '{contract.Name}' does not define entry '{reference.EntryId:D}'.");
        ShaderStageKind stage = ToShaderStageKind(descriptor.Stage);
        if (reference.Stage != stage)
        {
            throw new InvalidOperationException(
                $"Shader entry reference '{reference.EntryId:D}' declares {reference.Stage}, but the contract declares {stage}.");
        }

        GeneratedShaderEntry entry = module.FindEntry(descriptor.Name)
            ?? throw new InvalidOperationException(
                $"Generated shader module '{module.Name}' does not contain contract entry '{descriptor.Name}'.");
        if (entry.Stage != stage)
        {
            throw new InvalidOperationException(
                $"Generated shader entry '{entry.Name}' declares {entry.Stage}, but the contract declares {stage}.");
        }

        return entry;
    }

    internal static ResolvedShaderProgram ResolveProgram(
        GeneratedShaderModule module,
        ShaderProgramReference reference)
    {
        ArgumentNullException.ThrowIfNull(module);
        ShaderContract contract = GetContract(module);
        ValidateContractId(contract, reference.ContractAssetId);

        ShaderProgramDescriptor program = contract.FindProgram(reference.ProgramId.ToString("D"))
            ?? throw new InvalidOperationException(
                $"Shader contract '{contract.Name}' does not define program '{reference.ProgramId:D}'.");
        GeneratedShaderEntry[] entries = new GeneratedShaderEntry[program.EntryIds.Count];
        for (int i = 0; i < entries.Length; i++)
        {
            string entryId = program.EntryIds[i];
            ShaderContractEntry descriptor = contract.FindEntry(entryId)
                ?? throw new InvalidOperationException(
                    $"Shader program '{program.Name}' references missing entry '{entryId}'.");
            GeneratedShaderEntry entry = module.FindEntry(descriptor.Name)
                ?? throw new InvalidOperationException(
                    $"Generated shader module '{module.Name}' does not contain program entry '{descriptor.Name}'.");
            if (entry.Stage != ToShaderStageKind(descriptor.Stage))
            {
                throw new InvalidOperationException(
                    $"Generated shader entry '{entry.Name}' does not match the stage declared by its shader contract.");
            }

            entries[i] = entry;
        }

        return new ResolvedShaderProgram(program, entries);
    }

    internal static ShaderPassSource CreatePassSource(
        GeneratedShaderModule module,
        ShaderProgramReference reference)
        => CreatePassSource(module, reference, logicalPathOverride: null);

    private static ShaderPassSource CreatePassSource(
        GeneratedShaderModule module,
        ShaderProgramReference reference,
        string? logicalPathOverride)
    {
        ShaderContract contract = GetContract(module);
        ResolvedShaderProgram resolved = ResolveProgram(module, reference);
        ShaderProgramDescriptor program = resolved.Descriptor;
        foreach (ShaderVariantDomain domain in contract.VariantDomains)
        {
            if (!domain.IsFinite)
            {
                throw new InvalidOperationException(
                    $"Material shader '{contract.Name}' declares unbounded variant domain '{domain.Name}'. Declare finite choices.");
            }
        }
        if (program.Kind != ShaderProgramKind.Graphics)
        {
            throw new InvalidOperationException(
                $"Shader program '{program.Name}' is {program.Kind}, not a graphics program.");
        }

        GeneratedShaderEntry? vertex = null;
        GeneratedShaderEntry? pixel = null;
        GeneratedShaderEntry? mesh = null;
        GeneratedShaderEntry? amplification = null;
        foreach (GeneratedShaderEntry entry in resolved.Entries)
        {
            switch (entry.Stage)
            {
                case ShaderStageKind.Vertex when vertex is null:
                    vertex = entry;
                    break;
                case ShaderStageKind.Pixel when pixel is null:
                    pixel = entry;
                    break;
                case ShaderStageKind.Mesh when mesh is null:
                    mesh = entry;
                    break;
                case ShaderStageKind.Amplification when amplification is null:
                    amplification = entry;
                    break;
                default:
                    throw new InvalidOperationException(
                        $"Shader program '{program.Name}' contains duplicate or unsupported stage '{entry.Stage}'.");
            }
        }

        if ((vertex is null) == (mesh is null) || pixel is null)
        {
            throw new InvalidOperationException(
                $"Graphics shader program '{program.Name}' must contain either a vertex/pixel pair or a mesh/pixel pair.");
        }

        string? logicalPath = ResolveLogicalPath(module, contract, logicalPathOverride);
        if (string.IsNullOrWhiteSpace(logicalPath))
        {
            throw new InvalidOperationException(
                $"Shader contract '{contract.Name}' does not declare a logical source path for program '{program.Name}'.");
        }

        var source = new ShaderPassSource
        {
            LogicalPath = logicalPath,
            RequiredFeatures = (ShaderFeature)(contract.RequiredFeatures | program.RequiredFeatures),
            PixelEntryPoint = pixel.Name,
            AmplificationEntryPoint = amplification?.Name,
            ProgramKeyMetadata = CreateProgramKeyMetadata(module, contract, resolved)
        };
        return vertex is not null
            ? source with { VertexEntryPoint = vertex.Name }
            : source with { MeshEntryPoint = mesh!.Name };
    }

    internal static ShaderPassSource CreatePassSource(
        GeneratedShaderModule module,
        ShaderSurfacePassReference reference)
    {
        ArgumentNullException.ThrowIfNull(module);
        ShaderContract contract = GetContract(module);
        ValidateContractId(contract, reference.Surface.ContractAssetId);
        ValidateContractId(contract, reference.Program.ContractAssetId);

        ShaderSurfaceDescriptor surface = contract.FindSurface(reference.Surface.SurfaceId)
            ?? throw new InvalidOperationException(
                $"Shader contract '{contract.Name}' does not define surface '{reference.Surface.SurfaceId:D}'.");
        if (surface.Family == ShaderSurfaceFamily.None)
        {
            throw new InvalidOperationException(
                $"Shader surface '{surface.Name}' does not inherit a standard rendering pass family.");
        }

        ShaderSurfacePassDescriptor pass = surface.Passes.FirstOrDefault(candidate => candidate.Pass == reference.Pass)
            ?? throw new InvalidOperationException(
                $"Shader surface '{surface.Name}' does not declare a '{reference.Pass}' pass override.");
        if (!string.Equals(pass.ProgramId, reference.Program.ProgramId.ToString("D"), StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Shader surface '{surface.Name}' maps '{reference.Pass}' to program '{pass.ProgramId}', not '{reference.Program.ProgramId:D}'.");
        }

        if (pass.LogicalPath is not null && string.IsNullOrWhiteSpace(pass.LogicalPath))
        {
            throw new InvalidOperationException(
                $"Shader surface '{surface.Name}' pass '{reference.Pass}' declares an empty logical path.");
        }

        return CreatePassSource(module, reference.Program, pass.LogicalPath);
    }

    private static string? ResolveLogicalPath(
        GeneratedShaderModule module,
        ShaderContract contract,
        string? logicalPathOverride)
    {
        if (!string.IsNullOrWhiteSpace(logicalPathOverride))
        {
            return logicalPathOverride;
        }

        if (!string.IsNullOrWhiteSpace(contract.LogicalPath))
        {
            return contract.LogicalPath;
        }

        GeneratedShaderArtifact? artifact = module.Artifacts.FirstOrDefault(candidate =>
            (candidate.Language is ShaderLanguage.Hlsl or ShaderLanguage.Wgsl) && candidate.EntryIds.Count == 0)
            ?? module.Artifacts.FirstOrDefault(candidate => candidate.Language is ShaderLanguage.Hlsl or ShaderLanguage.Wgsl);
        if (artifact is not null)
        {
            string path = artifact.LogicalPath.Replace('\\', '/');
            if (path.StartsWith("Hlsl/", StringComparison.Ordinal))
            {
                path = path.Substring("Hlsl/".Length);
            }
            else if (path.StartsWith("Wgsl/", StringComparison.Ordinal))
            {
                path = path.Substring("Wgsl/".Length);
            }

            int entries = path.IndexOf("/entries/", StringComparison.Ordinal);
            if (entries >= 0)
            {
                path = path.Substring(0, entries);
            }

            if (path.EndsWith(".hlsl", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".wgsl", StringComparison.OrdinalIgnoreCase))
            {
                path = path[..^5];
            }

            if (!string.IsNullOrWhiteSpace(path))
            {
                return path;
            }
        }

        return string.IsNullOrWhiteSpace(module.Name) ? contract.Name : module.Name;
    }

    internal static ShaderContract GetContract(GeneratedShaderModule module) =>
        module.Contract ?? throw new InvalidOperationException(
            $"Generated shader module '{module.Name}' does not include a typed shader contract.");

    internal static void ValidateContractId(ShaderContract contract, Guid contractAssetId)
    {
        if (!Guid.TryParse(contract.AssetId, out Guid contractId) || contractId != contractAssetId)
        {
            throw new InvalidOperationException(
                $"Shader reference belongs to contract '{contractAssetId:D}', not '{contract.AssetId}'.");
        }
    }

    private static ShaderStageKind ToShaderStageKind(ShaderContractStage stage) => stage switch
    {
        ShaderContractStage.Vertex => ShaderStageKind.Vertex,
        ShaderContractStage.Pixel => ShaderStageKind.Pixel,
        ShaderContractStage.Compute => ShaderStageKind.Compute,
        ShaderContractStage.Mesh => ShaderStageKind.Mesh,
        ShaderContractStage.Amplification => ShaderStageKind.Amplification,
        _ => throw new InvalidOperationException($"Unknown shader contract stage '{stage}'.")
    };

    private static ShaderProgramKeyMetadata CreateProgramKeyMetadata(
        GeneratedShaderModule module,
        ShaderContract contract,
        ResolvedShaderProgram resolved)
    {
        string layoutFingerprint = ShaderResourceLayout.ComputeLayoutFingerprint(contract, resolved.Entries);
        string? hlslDependencies = ComputeDependencyFingerprint(module, contract, resolved.Entries, ShaderLanguage.Hlsl);
        string? wgslDependencies = ComputeDependencyFingerprint(module, contract, resolved.Entries, ShaderLanguage.Wgsl);
        return new ShaderProgramKeyMetadata(
            $"{contract.AssetId}:{resolved.Descriptor.AssetId}",
            layoutFingerprint,
            contract.SchemaVersion,
            hlslDependencies,
            wgslDependencies);
    }

    private static string? ComputeDependencyFingerprint(
        GeneratedShaderModule module,
        ShaderContract contract,
        IReadOnlyList<GeneratedShaderEntry> entries,
        ShaderLanguage language)
    {
        var artifacts = new List<(string EntryId, string Fingerprint)>();
        foreach (GeneratedShaderEntry entry in entries.OrderBy(static entry => entry.Name, StringComparer.Ordinal))
        {
            ShaderContractEntry descriptor = contract.Entries.FirstOrDefault(candidate =>
                    string.Equals(candidate.Name, entry.Name, StringComparison.Ordinal))
                ?? throw new InvalidOperationException(
                    $"Shader contract '{contract.Name}' does not define entry '{entry.Name}'.");
            GeneratedShaderArtifact[] entryArtifacts = module.Artifacts
                .Where(artifact =>
                    artifact.Language == language &&
                    artifact.EntryIds.Contains(descriptor.AssetId, StringComparer.Ordinal))
                .OrderBy(static artifact => artifact.Profile, StringComparer.Ordinal)
                .ThenBy(static artifact => artifact.Fingerprint, StringComparer.Ordinal)
                .ToArray();
            if (entryArtifacts.Length == 0 || entryArtifacts.Any(static artifact =>
                    string.IsNullOrWhiteSpace(artifact.Fingerprint)))
            {
                return null;
            }

            foreach (GeneratedShaderArtifact artifact in entryArtifacts)
            {
                artifacts.Add((descriptor.AssetId, artifact.Fingerprint!));
            }
        }

        using MemoryStream bytes = new();
        using (var writer = new BinaryWriter(bytes, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write("AibouShaderDependencies/v1");
            foreach ((string entryId, string fingerprint) in artifacts)
            {
                writer.Write(entryId);
                writer.Write(fingerprint);
            }
        }

        return Convert.ToHexString(SHA256.HashData(bytes.GetBuffer().AsSpan(0, (int)bytes.Length)));
    }

    internal sealed record ResolvedShaderProgram(
        ShaderProgramDescriptor Descriptor,
        IReadOnlyList<GeneratedShaderEntry> Entries);
}
