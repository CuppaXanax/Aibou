using System.Buffers.Binary;
using System.Runtime.Versioning;
using Aibou.Rendering.Shaders.BuiltIn;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Xunit;

namespace Aibou.UnitTests;

[SupportedOSPlatform("windows10.0")]
public sealed class SmaaOfflineCompilerTests
{
    [Fact]
    public void MorphologicalStagesCompileToDxilAndSpirvWhenDxcIsAvailable()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        string cacheDirectory = Path.Combine(AppContext.BaseDirectory, "SmaaOfflineCompilerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(cacheDirectory);
        try
        {
            DxcShaderCompiler dxil;
            SpirvDxcShaderCompiler spirv;
            try
            {
                dxil = new DxcShaderCompiler(cacheDirectory: Path.Combine(cacheDirectory, "dxil"));
                spirv = new SpirvDxcShaderCompiler(cacheDirectory: Path.Combine(cacheDirectory, "spirv"));
            }
            catch (FileNotFoundException)
            {
                return;
            }

            (string Name, string Hlsl, string VertexEntry, string PixelEntry)[] stages =
            [
                ("SmaaEdge", SmaaEdgeShader.Hlsl, "EdgeVS", "EdgePS"),
                ("SmaaBlendWeights", SmaaBlendWeightShader.Hlsl, "BlendVS", "BlendPS"),
                ("SmaaNeighborhood", SmaaNeighborhoodShader.Hlsl, "NeighborhoodVS", "NeighborhoodPS")
            ];
            foreach ((string name, string hlsl, string vertexEntry, string pixelEntry) in stages)
            {
                AssertCompilePair(dxil, hlsl, name, vertexEntry, pixelEntry, spirv: false);
                AssertCompilePair(spirv, hlsl, name, vertexEntry, pixelEntry, spirv: true);
            }
        }
        finally
        {
            if (Directory.Exists(cacheDirectory))
            {
                Directory.Delete(cacheDirectory, recursive: true);
            }
        }
    }

    private static void AssertCompilePair(
        IShaderCompiler compiler,
        string source,
        string name,
        string vertexEntry,
        string pixelEntry,
        bool spirv)
    {
        ShaderCompileResult vertex = compiler.Compile(new ShaderCompileRequest(name, source, vertexEntry, ShaderStage.Vertex));
        ShaderCompileResult pixel = compiler.Compile(new ShaderCompileRequest(name, source, pixelEntry, ShaderStage.Pixel));
        uint expectedMagic = spirv ? 0x07230203u : 0x43425844u;
        Assert.Equal(expectedMagic, BinaryPrimitives.ReadUInt32LittleEndian(vertex.Bytecode));
        Assert.Equal(expectedMagic, BinaryPrimitives.ReadUInt32LittleEndian(pixel.Bytecode));
    }
}
