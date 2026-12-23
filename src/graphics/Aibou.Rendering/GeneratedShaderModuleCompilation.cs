using Aibou.Core.Hosting;
using Aibou.Rhi;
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
}
