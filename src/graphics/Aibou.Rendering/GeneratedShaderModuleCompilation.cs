using Aibou.Core.Hosting;
using Aibou.RHI;
using Aibou.Rendering.Shaders;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;
using static Aibou.Shaders.ShaderEntryCompiler;

namespace Aibou.Rendering;

/// <summary>Creates target-specific compile requests and compiles generated shader modules.</summary>
public static class GeneratedShaderModuleCompilation
{
    /// <summary>Creates a target-specific compile request for a stable generated shader entry reference.</summary>
    public static ShaderCompileRequest CreateShaderCompileRequest(
        this GeneratedShaderModule module,
        IRHIDevice device,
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
        RHIShaderTarget target,
        ShaderEntryReference entry,
        string? requestName = null,
        IReadOnlyDictionary<string, string>? defines = null)
    {
        GeneratedShaderEntry resolved = ShaderProgramContractResolver.ResolveEntry(module, entry);
        return CreateTypedCompileRequest(module, target, resolved, requestName, defines);
    }

    /// <summary>Creates a generated shader request after applying optional source providers.</summary>
    public static ShaderCompileRequest CreateShaderCompileRequest(
        this GeneratedShaderModule module,
        RHIShaderTarget target,
        ShaderEntryReference entry,
        string? requestName,
        IReadOnlyDictionary<string, string>? defines,
        IShaderSourceProvider? overrides,
        IShaderSourceProvider? fallback)
    {
        ArgumentNullException.ThrowIfNull(module);
        ShaderCompileRequest request = module.CreateShaderCompileRequest(target, entry, requestName, defines);
        return ApplySourceProviders(module, target, request, overrides, fallback);
    }

    /// <summary>Compiles a generated shader entry with the compiler registered in <paramref name="services"/>.</summary>
    /// <param name="module">The generated shader module.</param>
    /// <param name="device">The device whose target and capabilities select the compile request.</param>
    /// <param name="services">The Aibou service provider containing an <see cref="IShaderCompiler"/>.</param>
    /// <param name="entry">The stable typed shader entry reference.</param>
    /// <param name="requestName">An optional compile request name; defaults to the module name.</param>
    /// <param name="defines">Optional compiler defines.</param>
    /// <returns>The compiled shader bytecode.</returns>
    /// <exception cref="InvalidOperationException">No <see cref="IShaderCompiler"/> is registered.</exception>
    public static ShaderCompileResult CompileShader(
        this GeneratedShaderModule module,
        IRHIDevice device,
        IAibouServiceProvider services,
        ShaderEntryReference entry,
        string? requestName = null,
        IReadOnlyDictionary<string, string>? defines = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        IShaderCompiler? compiler = services.GetService<IShaderCompiler>();
        if (compiler is null)
        {
            throw new InvalidOperationException("No IShaderCompiler is registered in the supplied service provider.");
        }

        return module.CompileShader(device, compiler, entry, requestName, defines);
    }

    /// <summary>Compiles a generated shader entry selected by its stable typed reference.</summary>
    public static ShaderCompileResult CompileShader(
        this GeneratedShaderModule module,
        IRHIDevice device,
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
        IRHIDevice device,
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
        RHIShaderTarget target,
        ShaderProgramReference program,
        string? requestNamePrefix = null,
        IReadOnlyDictionary<string, string>? defines = null,
        IShaderSourceProvider? overrides = null,
        IShaderSourceProvider? fallback = null) =>
        CreateGraphicsProgramRequestsCore(module, target, program, requestNamePrefix, defines, overrides, fallback, null);

    private static System.Collections.ObjectModel.ReadOnlyCollection<ShaderCompileRequest> CreateGraphicsProgramRequestsCore(
        GeneratedShaderModule module,
        RHIShaderTarget target,
        ShaderProgramReference program,
        string? requestNamePrefix,
        IReadOnlyDictionary<string, string>? defines,
        IShaderSourceProvider? overrides,
        IShaderSourceProvider? fallback,
        IRHIDevice? device)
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
        RHIShaderTarget target,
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
}
