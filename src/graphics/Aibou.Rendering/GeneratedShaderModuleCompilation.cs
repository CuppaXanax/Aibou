using Aibou.Core.Hosting;
using Aibou.Rhi;
using Aibou.Shaders;

namespace Aibou.Rendering;

/// <summary>Creates target-specific compile requests and compiles generated shader modules.</summary>
public static class GeneratedShaderModuleCompilation
{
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
        ShaderCompileRequest request = module.CreateShaderCompileRequest(
            device.ShaderTarget,
            entryPointName,
            requestName,
            defines);
        ValidateDeviceCapabilities(request.EntryPoint, request.Stage, module.RequiredFeatures, device);
        return request;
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
        ArgumentException.ThrowIfNullOrWhiteSpace(entryPointName);
        ArgumentException.ThrowIfNullOrWhiteSpace(target.Profile);

        ShaderLanguage language = target.Language switch
        {
            RhiShaderLanguage.Hlsl => ShaderLanguage.Hlsl,
            RhiShaderLanguage.Wgsl => ShaderLanguage.Wgsl,
            _ => throw new NotSupportedException($"Shader target language '{target.Language}' is not supported.")
        };
        GeneratedShaderEntry? entry = module.FindEntry(entryPointName);
        if (entry is null)
        {
            throw new ArgumentException(
                $"Shader module '{module.Name}' does not contain entry point '{entryPointName}'.",
                nameof(entryPointName));
        }

        ShaderFeature requiredFeatures = module.RequiredFeatures | entry.RequiredFeatures;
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

        if (!module.TryGetArtifact(language, out GeneratedShaderArtifact? artifact))
        {
            throw new NotSupportedException(
                $"Shader module '{module.Name}' has no {language} artifact for target profile '{target.Profile}'.");
        }

        string name = requestName ?? module.Name;
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ShaderStage stage = ToRhiStage(entry.Stage);
        string compileProfile = GetStableCompileProfile(target, stage, requiredFeatures);
        return new ShaderCompileRequest(name, artifact.Source, entry.Name, stage, defines, compileProfile);
    }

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
