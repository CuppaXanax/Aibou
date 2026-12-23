using Aibou.Rhi;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Rendering.Shaders;

/// <summary>Creates pipelines with the resource layout of the selected shader implementations.</summary>
public static class ShaderPipelineFactory
{
    /// <summary>
    /// Compiles and creates a graphics pipeline from a typed program reference. The callback configures fixed-function
    /// state; shader bytecode and entry points are resolved from the contract and cannot be supplied by the caller.
    /// </summary>
    public static RhiPipelineHandle CreateGraphics(
        IRhiDevice device,
        IShaderCompiler compiler,
        GeneratedShaderModule module,
        ShaderProgramReference program,
        Func<RhiGraphicsPipelineDesc, RhiGraphicsPipelineDesc> configure)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(compiler);
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(configure);

        CompiledGraphicsShaderProgram compiled =
            module.CompileGraphicsProgram(device, compiler, program);
        RhiGraphicsPipelineDesc state = configure(new RhiGraphicsPipelineDesc
        {
            VertexShaderBytecode = ReadOnlyMemory<byte>.Empty,
            PixelShaderBytecode = ReadOnlyMemory<byte>.Empty
        }) ?? throw new InvalidOperationException("The pipeline configuration callback returned null.");

        return device.CreateGraphicsPipeline(state with
        {
            ShaderLayout = module.CreateSelectedLayout(compiled.VertexEntryPoint, compiled.PixelEntryPoint),
            Bindings = null,
            VertexShaderBytecode = compiled.VertexShader.Bytecode,
            PixelShaderBytecode = compiled.PixelShader.Bytecode,
            VertexEntryPoint = compiled.VertexEntryPoint,
            PixelEntryPoint = compiled.PixelEntryPoint
        });
    }

    /// <summary>Creates a compute pipeline from a generated program and its selected resource layout.</summary>
    public static RhiPipelineHandle CreateCompute(
        IRhiDevice device,
        IShaderCompiler compiler,
        GeneratedShaderModule module,
        ShaderProgramReference program,
        Func<RhiComputePipelineDesc, RhiComputePipelineDesc>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(compiler);
        var resolved = ShaderProgramContractResolver.ResolveProgram(module, program);
        if (resolved.Descriptor.Kind != ShaderProgramKind.Compute ||
            resolved.Entries is not [{ Stage: ShaderStageKind.Compute } entry])
        {
            throw new InvalidOperationException($"Shader program '{resolved.Descriptor.Name}' must contain one compute entry.");
        }
        var request = module.CreateShaderCompileRequest(
            device,
            new ShaderEntryReference(program.ContractAssetId, Guid.Parse(entry.AssetId), entry.Stage));
        var layout = module.CreateSelectedLayout(request.EntryPoint);
        var state = new RhiComputePipelineDesc { ComputeShaderBytecode = ReadOnlyMemory<byte>.Empty };
        if (configure is not null)
        {
            state = configure(state) ?? throw new InvalidOperationException("The pipeline configuration callback returned null.");
        }
        return device.CreateComputePipeline(state with
        {
            ComputeShaderBytecode = compiler.Compile(request).Bytecode,
            EntryPoint = request.EntryPoint,
            ShaderLayout = layout,
            Bindings = null
        });
    }
}
