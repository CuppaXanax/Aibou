using System.Buffers.Binary;
using Aibou.Rendering;
using Aibou.Rendering.Shaders;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed class VulkanRayQueryCompilationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HybridReflectionVariantsCompileOffline(bool rays)
    {
        var options = new RendererOptions { EnableHybridReflections = true };
        options.AddPathTracing();
        var tier = new RendererShaderTier("reflection", rayTracing: rays, shaderModel66: true);
        var requests = RendererBuiltInShaderRequests.ForRenderer(options, tier, RHIShaderTarget.Hlsl6_6)
            .Where(request => request.EntryPoint is "ReflectionTraceCS" or "ReflectionResolveCS").ToArray();
        Assert.Equal(2, requests.Length);
        foreach (var request in requests)
        {
            if (OperatingSystem.IsWindows())
            {
                Assert.NotEmpty(new DxcShaderCompiler().Compile(request).Bytecode);
            }
            if (!VulkanTestEnvironment.HasSpirvDxc)
            {
                throw Xunit.Sdk.SkipException.ForSkip("SPIR-V DXC is unavailable.");
            }
            var bytecode = new SpirvDxcShaderCompiler().Compile(request).Bytecode;
            var decorations = ReadDecorations(bytecode);
            bool expectQuery = rays && request.EntryPoint == "ReflectionTraceCS";
            Assert.Equal(expectQuery, decorations.Opcodes.Contains(4477));
            Assert.Equal(expectQuery, decorations.Opcodes.Contains(5341));
        }
    }

    [Fact]
    public void DxcCompilesInlineRayQueryAndMapsSpaceNineToSetOneBindingThree()
    {
        if (!VulkanTestEnvironment.HasSpirvDxc)
        {
            return;
        }

        SpirvDxcShaderCompiler compiler = new();
        var options = new RendererOptions { UseDefault3DPasses = false, EnableRayQueries = true };
        var tier = new RendererShaderTier("ray", rayTracing: true, shaderModel66: true);
        ShaderCompileRequest request = RendererBuiltInShaderRequests.ForRenderer(options, tier, RHIShaderTarget.Hlsl6_6)
            .Single(request => request.EntryPoint == "HardwareRayQueryCS");
        byte[] bytecode = compiler.Compile(request).Bytecode;

        Assert.True(bytecode.Length >= 20);
        Assert.Equal(0x07230203u, BinaryPrimitives.ReadUInt32LittleEndian(bytecode));
        (Dictionary<uint, uint> descriptorSets, Dictionary<uint, uint> descriptorBindings, HashSet<ushort> opcodes) =
            ReadDecorations(bytecode);
        Assert.Contains((ushort)5341, opcodes);
        Assert.Contains((ushort)4477, opcodes);
        Assert.Contains(
            descriptorSets.Keys,
            target => descriptorSets[target] == VulkanBindingAbi.BindlessSampledImageSet &&
                descriptorBindings.TryGetValue(target, out uint binding) &&
                binding == VulkanBindingAbi.BindlessAccelerationStructureBinding);
    }

    private static (Dictionary<uint, uint> DescriptorSets, Dictionary<uint, uint> DescriptorBindings, HashSet<ushort> Opcodes)
        ReadDecorations(ReadOnlySpan<byte> bytecode)
    {
        Dictionary<uint, uint> descriptorSets = [];
        Dictionary<uint, uint> descriptorBindings = [];
        HashSet<ushort> opcodes = [];
        int wordCount = bytecode.Length / sizeof(uint);
        for (int offset = 5; offset < wordCount;)
        {
            uint instruction = BinaryPrimitives.ReadUInt32LittleEndian(bytecode.Slice(offset * sizeof(uint)));
            int instructionWords = checked((int)(instruction >> 16));
            Assert.True(instructionWords > 0 && offset <= wordCount - instructionWords);
            ushort opcode = (ushort)instruction;
            opcodes.Add(opcode);
            if (opcode == 71 && instructionWords >= 4)
            {
                uint target = BinaryPrimitives.ReadUInt32LittleEndian(bytecode.Slice((offset + 1) * sizeof(uint)));
                uint decoration = BinaryPrimitives.ReadUInt32LittleEndian(bytecode.Slice((offset + 2) * sizeof(uint)));
                uint value = BinaryPrimitives.ReadUInt32LittleEndian(bytecode.Slice((offset + 3) * sizeof(uint)));
                if (decoration == 34)
                {
                    descriptorSets[target] = value;
                }
                else if (decoration == 33)
                {
                    descriptorBindings[target] = value;
                }
            }

            offset += instructionWords;
        }

        return (descriptorSets, descriptorBindings, opcodes);
    }
}
