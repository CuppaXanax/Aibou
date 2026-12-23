using System.Security.Cryptography;
using System.Text;
using Aibou.Rhi;
using Aibou.Shaders.Contracts;

namespace Aibou.Shaders;

internal static class ShaderEntryCompiler
{
    private static ShaderFeature RequiredFeatures(GeneratedShaderModule module, GeneratedShaderEntry entry) =>
        (module.Contract is { } contract ? (ShaderFeature)contract.RequiredFeatures : module.RequiredFeatures) |
        entry.RequiredFeatures;

    internal static ShaderCompileRequest CreateTypedCompileRequest(
        GeneratedShaderModule module,
        RhiShaderTarget target,
        GeneratedShaderEntry entry,
        string? requestName,
        IReadOnlyDictionary<string, string>? defines,
        IRhiDevice? device = null)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentException.ThrowIfNullOrWhiteSpace(target.Profile);
        ShaderLanguage language = target.Language switch
        {
            RhiShaderLanguage.Hlsl => ShaderLanguage.Hlsl,
            RhiShaderLanguage.Wgsl => ShaderLanguage.Wgsl,
            _ => throw new NotSupportedException($"Shader target language '{target.Language}' is not supported.")
        };
        GeneratedShaderArtifact? artifact;
        if (module.Contract is not null && entry.AssetId.Length != 0)
        {
            if (!module.TrySelectArtifact(language, FindReference(module, entry), AvailableFeatures(target, device),
                    out var selected, out artifact))
            {
                throw new NotSupportedException(
                    $"Shader '{module.Name}.{entry.Name}' has no compatible {language} implementation or declared fallback for '{target.Profile}' ({entry.RequiredFeatures}).");
            }
            entry = selected;
        }
        else if (!module.TryGetArtifact(language, out artifact))
        {
            throw new NotSupportedException(
                $"Shader module '{module.Name}' has no {language} artifact for target profile '{target.Profile}'.");
        }

        ShaderFeature requiredFeatures = RequiredFeatures(module, entry);
        if (entry.Stage is ShaderStageKind.Mesh or ShaderStageKind.Amplification && language != ShaderLanguage.Hlsl)
        {
            throw new NotSupportedException(
                $"Shader entry point '{entry.Name}' uses the {entry.Stage} stage, which is not supported by {language}.");
        }

        if (!SupportsFeatures(target, requiredFeatures))
        {
            throw new NotSupportedException(
                $"Shader entry point '{entry.Name}' requires {requiredFeatures}, which is not available for target profile '{target.Profile}'.");
        }

        string name = requestName ?? module.Name;
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ShaderStage stage = ToRhiStage(entry.Stage);
        if (device is not null)
        {
            ValidateDeviceCapabilities(entry.Name, stage, requiredFeatures, device);
        }
        string profile = GetStableCompileProfile(target, stage, requiredFeatures);
        ShaderProgramKey? key = null;
        if (module.Contract is { } contract && entry.AssetId.Length != 0)
        {
            key = new ShaderProgramKey(
                $"{contract.AssetId}:{entry.AssetId}", string.Empty, target.IsWgsl ? "wgsl" : "hlsl", profile,
                ShaderResourceLayout.ComputeLayoutFingerprint(contract, [entry]), contract.SchemaVersion,
                artifact.Fingerprint ?? Fingerprint(artifact.Source));
        }
        return new ShaderCompileRequest(name, artifact.Source, entry.Name, stage, defines, profile, key);
    }

    internal static string Fingerprint(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static ShaderFeature AvailableFeatures(RhiShaderTarget target, IRhiDevice? device)
    {
        if (!target.IsHlsl)
        {
            return ShaderFeature.None;
        }

        var caps = device?.Capabilities;
        bool Supports(ShaderFeature feature) => SupportsFeatures(target, feature) &&
            (caps is not { } hw || SupportsShaderModel(hw.ShaderModelMajor, hw.ShaderModelMinor, 6, MinimumMinor(feature)));
        ShaderFeature Include(ShaderFeature feature, bool enabled) =>
            enabled && Supports(feature) ? feature : ShaderFeature.None;
        return Include(ShaderFeature.Int64, true) |
            Include(ShaderFeature.WaveOperations, caps?.SupportsWaveOps != false) |
            Include(ShaderFeature.MeshShaders, caps?.MeshShaderTier is not < 1) |
            Include(ShaderFeature.RayTracing, caps?.SupportsRayTracing != false) |
            Include(ShaderFeature.BindlessResources, caps?.BindlessTier is not < 1);
    }

    internal static ShaderEntryReference FindReference(GeneratedShaderModule module, GeneratedShaderEntry entry)
    {
        ShaderContract contract = module.Contract ?? throw new InvalidOperationException($"Missing shader contract for '{module.Name}'.");
        ShaderContractEntry descriptor = contract.Entries.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, entry.Name, StringComparison.Ordinal))
            ?? throw new InvalidOperationException(
                $"Shader contract '{contract.Name}' does not describe entry '{entry.Name}'.");
        if (!Guid.TryParse(contract.AssetId, out Guid contractId) ||
            !Guid.TryParse(descriptor.AssetId, out Guid entryId))
        {
            throw new InvalidOperationException(
                $"Shader contract '{contract.Name}' contains a non-GUID asset identity.");
        }

        return new ShaderEntryReference(contractId, entryId, entry.Stage);
    }

    private static ShaderStage ToRhiStage(ShaderStageKind stage) => stage switch
    {
        ShaderStageKind.Vertex => ShaderStage.Vertex,
        ShaderStageKind.Pixel => ShaderStage.Pixel,
        ShaderStageKind.Compute => ShaderStage.Compute,
        ShaderStageKind.Mesh => ShaderStage.Mesh,
        ShaderStageKind.Amplification => ShaderStage.Amplification,
        _ => throw new NotSupportedException($"Shader stage '{stage}' is not supported.")
    };

    internal static bool SupportsFeatures(RhiShaderTarget target, ShaderFeature required)
    {
        const ShaderFeature known = ShaderFeature.Int64 | ShaderFeature.RayTracing | ShaderFeature.MeshShaders |
            ShaderFeature.BindlessResources | ShaderFeature.WaveOperations;
        if (!target.IsHlsl || (required & ~known) != 0)
        {
            return target.IsWgsl && required == ShaderFeature.None;
        }

        if (string.IsNullOrEmpty(target.Profile))
        {
            return required == ShaderFeature.None;
        }

        int separator = target.Profile.IndexOf('_', StringComparison.Ordinal);
        return separator > 0 && int.TryParse(target.Profile.AsSpan(0, separator), out int major) &&
            int.TryParse(target.Profile.AsSpan(separator + 1), out int minor) &&
            SupportsShaderModel(major, minor, 6, MinimumMinor(required));
    }

    internal static void ValidateDeviceCapabilities(string entry, ShaderStage stage, ShaderFeature required, IRhiDevice device)
    {
        if (stage is ShaderStage.Mesh or ShaderStage.Amplification)
        {
            required |= ShaderFeature.MeshShaders;
        }
        RhiDeviceCapabilities capabilities = device.Capabilities;
        int minimum = MinimumMinor(required);
        if (device.ShaderTarget.IsHlsl &&
            !SupportsShaderModel(capabilities.ShaderModelMajor, capabilities.ShaderModelMinor, 6, minimum))
        {
            throw new NotSupportedException(
                $"Shader entry point '{entry}' requires Shader Model 6.{minimum}, which is unavailable on device '{device.BackendName}'.");
        }

        if ((required & ShaderFeature.RayTracing) != 0 && !capabilities.SupportsRayTracing)
        {
            throw MissingCapability(entry, ShaderFeature.RayTracing, device);
        }

        if ((required & ShaderFeature.MeshShaders) != 0 && capabilities.MeshShaderTier < 1)
        {
            throw MissingCapability(entry, ShaderFeature.MeshShaders, device);
        }

        if ((required & ShaderFeature.BindlessResources) != 0 && capabilities.BindlessTier < 1)
        {
            throw MissingCapability(entry, ShaderFeature.BindlessResources, device);
        }

        if ((required & ShaderFeature.WaveOperations) != 0 && !capabilities.SupportsWaveOps)
        {
            throw MissingCapability(entry, ShaderFeature.WaveOperations, device);
        }
    }

    private static int MinimumMinor(ShaderFeature required) =>
        (required & (ShaderFeature.Int64 | ShaderFeature.BindlessResources)) != 0 ? 6 :
        (required & (ShaderFeature.RayTracing | ShaderFeature.MeshShaders)) != 0 ? 5 : 0;

    internal static string GetStableCompileProfile(
        RhiShaderTarget target,
        ShaderStage stage,
        ShaderFeature required)
    {
        if (stage is ShaderStage.Mesh or ShaderStage.Amplification)
        {
            required |= ShaderFeature.MeshShaders;
        }
        if (!SupportsFeatures(target, required))
        {
            throw new NotSupportedException($"Shader target '{target.Profile}' does not support {required}.");
        }
        return target.IsWgsl ? "wgsl" : MinimumMinor(required) switch { 6 => "6_6", 5 => "6_5", _ => "6_0" };
    }

    private static bool SupportsShaderModel(int major, int minor, int requiredMajor, int requiredMinor) =>
        major > requiredMajor || major == requiredMajor && minor >= requiredMinor;

    private static NotSupportedException MissingCapability(
        string entry,
        ShaderFeature feature,
        IRhiDevice device) =>
        new($"Shader entry point '{entry}' requires {feature}, which is unavailable on device '{device.BackendName}'.");
}
