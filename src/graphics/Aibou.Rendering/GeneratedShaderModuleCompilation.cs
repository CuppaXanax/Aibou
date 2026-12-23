using System.Security.Cryptography;
using System.Text;
using Aibou.Core.Hosting;
using Aibou.Rhi;
using Aibou.Rendering.Shaders;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Rendering;

/// <summary>Creates target-specific compile requests and compiles generated shader modules.</summary>
public static class GeneratedShaderModuleCompilation
{
    /// <summary>Creates a target-specific compile request for a stable generated shader entry reference.</summary>
    public static ShaderCompileRequest CreateShaderCompileRequest(
        this GeneratedShaderModule module,
        IRhiDevice device,
        ShaderEntryReference entry,
        string? requestName = null,
        IReadOnlyDictionary<string, string>? defines = null,
        IShaderSourceProvider? overrides = null,
        IShaderSourceProvider? fallback = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        GeneratedShaderEntry resolved = ShaderProgramContractResolver.ResolveEntry(module, entry);
        ShaderCompileRequest request = CreateTypedCompileRequest(
            module, device.ShaderTarget, resolved, requestName, defines, device);
        return ApplySourceProviders(module, device.ShaderTarget, request, overrides, fallback);
    }

    /// <summary>Creates a target-specific compile request for a stable generated shader entry reference.</summary>
    public static ShaderCompileRequest CreateShaderCompileRequest(
        this GeneratedShaderModule module,
        RhiShaderTarget target,
        ShaderEntryReference entry,
        string? requestName = null,
        IReadOnlyDictionary<string, string>? defines = null)
    {
        GeneratedShaderEntry resolved = ShaderProgramContractResolver.ResolveEntry(module, entry);
        return CreateTypedCompileRequest(module, target, resolved, requestName, defines);
    }

    /// <summary>
    /// Creates a compile request for an entry point using the shader target selected by <paramref name="device"/>.
    /// </summary>
    /// <param name="module">The generated shader module.</param>
    /// <param name="device">The device whose language, profile, and capabilities select the request.</param>
    /// <param name="entryPointName">The entry point to compile.</param>
    /// <param name="requestName">An optional compile request name; defaults to the module name.</param>
    /// <param name="defines">Optional compiler defines.</param>
    /// <returns>A compile request suitable for the selected device.</returns>
    public static ShaderCompileRequest CreateShaderCompileRequest(
        this GeneratedShaderModule module,
        IRhiDevice device,
        string entryPointName,
        string? requestName = null,
        IReadOnlyDictionary<string, string>? defines = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(module);
        return CreateTypedCompileRequest(module, device.ShaderTarget, RequireEntry(module, entryPointName),
            requestName, defines, device);
    }

    /// <summary>
    /// Creates a compile request for an entry point using an explicit shader target.
    /// </summary>
    /// <param name="module">The generated shader module.</param>
    /// <param name="target">The shader language and profile for the request.</param>
    /// <param name="entryPointName">The entry point to compile.</param>
    /// <param name="requestName">An optional compile request name; defaults to the module name.</param>
    /// <param name="defines">Optional compiler defines.</param>
    /// <returns>A compile request for <paramref name="target"/>.</returns>
    public static ShaderCompileRequest CreateShaderCompileRequest(
        this GeneratedShaderModule module,
        RhiShaderTarget target,
        string entryPointName,
        string? requestName = null,
        IReadOnlyDictionary<string, string>? defines = null)
    {
        ArgumentNullException.ThrowIfNull(module);
        return CreateTypedCompileRequest(module, target, RequireEntry(module, entryPointName), requestName, defines);
    }

    private static GeneratedShaderEntry RequireEntry(GeneratedShaderModule module, string entryPointName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryPointName);
        GeneratedShaderEntry? entry = module.FindEntry(entryPointName);
        if (entry is null)
        {
            throw new ArgumentException(
                $"Shader module '{module.Name}' does not contain entry point '{entryPointName}'.",
                nameof(entryPointName));
        }

        return entry;
    }

    private static ShaderFeature RequiredFeatures(GeneratedShaderModule module, GeneratedShaderEntry entry) =>
        (module.Contract is { } contract ? (ShaderFeature)contract.RequiredFeatures : module.RequiredFeatures) |
        entry.RequiredFeatures;

    /// <summary>Compiles a generated module entry point with the compiler registered in <paramref name="services"/>.</summary>
    /// <param name="module">The generated shader module.</param>
    /// <param name="device">The device whose target and capabilities select the compile request.</param>
    /// <param name="services">The Aibou service provider containing an <see cref="IShaderCompiler"/>.</param>
    /// <param name="entryPointName">The entry point to compile.</param>
    /// <param name="requestName">An optional compile request name; defaults to the module name.</param>
    /// <param name="defines">Optional compiler defines.</param>
    /// <returns>The compiled shader bytecode.</returns>
    /// <exception cref="InvalidOperationException">No <see cref="IShaderCompiler"/> is registered.</exception>
    public static ShaderCompileResult CompileShader(
        this GeneratedShaderModule module,
        IRhiDevice device,
        IAibouServiceProvider services,
        string entryPointName,
        string? requestName = null,
        IReadOnlyDictionary<string, string>? defines = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IShaderCompiler? compiler = services.GetService<IShaderCompiler>();
        if (compiler is null)
        {
            throw new InvalidOperationException("No IShaderCompiler is registered in the supplied service provider.");
        }

        return module.CompileShader(device, compiler, entryPointName, requestName, defines);
    }

    /// <summary>Compiles a generated module entry point with the supplied shader compiler.</summary>
    /// <param name="module">The generated shader module.</param>
    /// <param name="device">The device whose target and capabilities select the compile request.</param>
    /// <param name="compiler">The shader compiler.</param>
    /// <param name="entryPointName">The entry point to compile.</param>
    /// <param name="requestName">An optional compile request name; defaults to the module name.</param>
    /// <param name="defines">Optional compiler defines.</param>
    /// <returns>The compiled shader bytecode.</returns>
    public static ShaderCompileResult CompileShader(
        this GeneratedShaderModule module,
        IRhiDevice device,
        IShaderCompiler compiler,
        string entryPointName,
        string? requestName = null,
        IReadOnlyDictionary<string, string>? defines = null)
    {
        ArgumentNullException.ThrowIfNull(compiler);
        return compiler.Compile(module.CreateShaderCompileRequest(device, entryPointName, requestName, defines));
    }

    /// <summary>Compiles a generated shader entry selected by its stable typed reference.</summary>
    public static ShaderCompileResult CompileShader(
        this GeneratedShaderModule module,
        IRhiDevice device,
        IShaderCompiler compiler,
        ShaderEntryReference entry,
        string? requestName = null,
        IReadOnlyDictionary<string, string>? defines = null)
    {
        ArgumentNullException.ThrowIfNull(compiler);
        return compiler.Compile(module.CreateShaderCompileRequest(device, entry, requestName, defines));
    }

    /// <summary>Compiles the vertex and pixel stages of a generated graphics program reference.</summary>
    public static CompiledGraphicsShaderProgram CompileGraphicsProgram(
        this GeneratedShaderModule module,
        IRhiDevice device,
        IShaderCompiler compiler,
        ShaderProgramReference program,
        string? requestNamePrefix = null,
        IReadOnlyDictionary<string, string>? defines = null,
        IShaderSourceProvider? sourceProvider = null,
        IShaderSourceProvider? fallback = null)
    {
        ArgumentNullException.ThrowIfNull(compiler);
        var requests = CreateGraphicsProgramRequestsCore(
            module,
            device.ShaderTarget,
            program,
            requestNamePrefix,
            defines,
            sourceProvider,
            fallback,
            device);

        ShaderCompileResult vertexShader = compiler.Compile(requests[0]);
        ShaderCompileResult pixelShader = compiler.Compile(requests[1]);
        return new CompiledGraphicsShaderProgram(
            requests[0].EntryPoint,
            requests[1].EntryPoint,
            vertexShader,
            pixelShader);
    }

    /// <summary>Creates target-specific compile requests for the vertex and pixel entries of a typed program.</summary>
    public static IReadOnlyList<ShaderCompileRequest> CreateGraphicsProgramRequests(
        this GeneratedShaderModule module,
        RhiShaderTarget target,
        ShaderProgramReference program,
        string? requestNamePrefix = null,
        IReadOnlyDictionary<string, string>? defines = null,
        IShaderSourceProvider? overrides = null,
        IShaderSourceProvider? fallback = null) =>
        CreateGraphicsProgramRequestsCore(module, target, program, requestNamePrefix, defines, overrides, fallback, null);

    private static System.Collections.ObjectModel.ReadOnlyCollection<ShaderCompileRequest> CreateGraphicsProgramRequestsCore(
        GeneratedShaderModule module,
        RhiShaderTarget target,
        ShaderProgramReference program,
        string? requestNamePrefix,
        IReadOnlyDictionary<string, string>? defines,
        IShaderSourceProvider? overrides,
        IShaderSourceProvider? fallback,
        IRhiDevice? device)
    {
        ShaderProgramContractResolver.ResolvedShaderProgram resolved =
            ShaderProgramContractResolver.ResolveProgram(module, program);
        if (resolved.Descriptor.Kind != ShaderProgramKind.Graphics)
        {
            throw new InvalidOperationException(
                $"Shader program '{resolved.Descriptor.Name}' is {resolved.Descriptor.Kind}, not a graphics program.");
        }

        GeneratedShaderEntry? vertex = null;
        GeneratedShaderEntry? pixel = null;
        foreach (GeneratedShaderEntry entry in resolved.Entries)
        {
            if (entry.Stage == ShaderStageKind.Vertex && vertex is null)
            {
                vertex = entry;
            }
            else if (entry.Stage == ShaderStageKind.Pixel && pixel is null)
            {
                pixel = entry;
            }
            else
            {
                throw new InvalidOperationException(
                    $"Graphics program '{resolved.Descriptor.Name}' must contain exactly one vertex and one pixel entry.");
            }
        }

        if (vertex is null || pixel is null)
        {
            throw new InvalidOperationException(
                $"Graphics program '{resolved.Descriptor.Name}' must contain exactly one vertex and one pixel entry.");
        }

        string prefix = requestNamePrefix ?? module.Name;
        return Array.AsReadOnly(new[]
        {
            ApplySourceProviders(module, target,
                CreateTypedCompileRequest(module, target, vertex, $"{prefix}_{vertex.Name}", defines, device),
                overrides, fallback),
            ApplySourceProviders(module, target,
                CreateTypedCompileRequest(module, target, pixel, $"{prefix}_{pixel.Name}", defines, device),
                overrides, fallback)
        });
    }

    internal static ShaderCompileRequest ApplySourceProviders(
        GeneratedShaderModule module,
        RhiShaderTarget target,
        ShaderCompileRequest request,
        IShaderSourceProvider? overrides,
        IShaderSourceProvider? fallback)
    {
        if (module.Contract?.LogicalPath is not { Length: > 0 } logicalPath)
        {
            return request;
        }

        string path = ShaderSourcePathResolver.Resolve(logicalPath, target);
        if ((overrides is not null && overrides.TryReadSource(path, out string source)) ||
            (fallback is not null && fallback.TryReadSource(path, out source)))
        {
            // Generated registries expose the aggregate module for includes, not an override.
            var language = target.IsWgsl ? ShaderLanguage.Wgsl : ShaderLanguage.Hlsl;
            if (source == request.Source || source == module.GetArtifact(language)?.Source)
            {
                return request;
            }
            var key = request.ProgramKey;
            return request with
            {
                Source = source,
                ProgramKey = key is null ? null : new ShaderProgramKey(
                    key.ProgramIdentity, key.NormalizedChoices, key.Target, key.TargetProfile,
                    key.LayoutFingerprint, key.SchemaVersion, Fingerprint(source))
            };
        }

        return request;
    }

    private static ShaderCompileRequest CreateTypedCompileRequest(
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
                ShaderProgramContractResolver.ComputeLayoutFingerprint(contract, [entry]), contract.SchemaVersion,
                artifact.Fingerprint ?? Fingerprint(artifact.Source));
        }
        return new ShaderCompileRequest(name, artifact.Source, entry.Name, stage, defines, profile, key);
    }

    private static string Fingerprint(string text) =>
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
        ShaderContract contract = ShaderProgramContractResolver.GetContract(module);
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
