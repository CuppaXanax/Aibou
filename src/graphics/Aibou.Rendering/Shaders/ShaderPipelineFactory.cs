using Aibou.Rhi;
using Aibou.Shaders;
using Aibou.Shaders.Contracts;

namespace Aibou.Rendering.Shaders;

/// <summary>Creates RHI graphics pipelines from generated, typed shader program compositions.</summary>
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
            VertexShaderBytecode = compiled.VertexShader.Bytecode,
            PixelShaderBytecode = compiled.PixelShader.Bytecode,
            VertexEntryPoint = compiled.VertexEntryPoint,
            PixelEntryPoint = compiled.PixelEntryPoint
        });
    }
}
