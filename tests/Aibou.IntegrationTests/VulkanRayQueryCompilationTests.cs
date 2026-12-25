using System.Buffers.Binary;
using Aibou.Rendering;
using Aibou.Rendering.Shaders;
using Aibou.Rhi;
using Aibou.Rhi.Vulkan;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed class VulkanRayQueryCompilationTests
{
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
        ShaderCompileRequest request = RendererBuiltInShaderRequests.ForRenderer(options, tier, RhiShaderTarget.Hlsl6_6)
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
