using Aibou.Rhi;
using Aibou.Rhi.D3D12;
using Aibou.Rhi.Vulkan;
using Aibou.Shaders;
using Aibou.Vfx;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed class VfxDiagnosticsShaderCompilationTests
{
    [Fact]
    public void DiagnosticsProgramsCompileOfflineForD3D12()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw Xunit.Sdk.SkipException.ForSkip("D3D12 DXC compilation is available only on Windows.");
        }

        CompileModules(new DxcShaderCompiler());
    }

    [Fact]
    public void DiagnosticsProgramsCompileOfflineForVulkan()
    {
        if (!VulkanTestEnvironment.HasSpirvDxc)
        {
            throw Xunit.Sdk.SkipException.ForSkip("SPIR-V DXC is unavailable.");
        }

        CompileModules(new SpirvDxcShaderCompiler());
    }

    private static void CompileModules(IShaderCompiler compiler)
    {
        CompileModule(compiler, VfxShaders.DiagnosticsBackground);
        CompileModule(compiler, VfxShaders.DiagnosticsParticles);
    }

    private static void CompileModule(IShaderCompiler compiler, GeneratedShaderModule module)
    {
        GeneratedShaderArtifact artifact = Assert.IsType<GeneratedShaderArtifact>(
            module.GetArtifact(ShaderLanguage.Hlsl));
        Assert.Equal(2, module.Entries.Count);
        foreach (GeneratedShaderEntry entry in module.Entries)
        {
            ShaderStage stage = entry.Stage switch
            {
                ShaderStageKind.Vertex => ShaderStage.Vertex,
                ShaderStageKind.Pixel => ShaderStage.Pixel,
                _ => throw new Xunit.Sdk.XunitException($"Unexpected diagnostics shader stage: {entry.Stage}.")
            };
            byte[] bytecode = compiler.Compile(new ShaderCompileRequest(
                module.Name, artifact.Source, entry.Name, stage)).Bytecode;
            Assert.NotEmpty(bytecode);
        }
    }
}
