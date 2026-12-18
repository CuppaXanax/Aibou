using Aibou.Rhi;
using Aibou.Rhi.Vulkan;

namespace Aibou.IntegrationTests;

internal static class VulkanTestEnvironment
{
    private static readonly Lazy<bool> SpirvDxcSupported = new(ProbeSpirvDxc);
    private static readonly Lazy<bool> VulkanDeviceSupported = new(ProbeVulkanDevice);

    internal static bool HasSpirvDxc => SpirvDxcSupported.Value;
    internal static bool HasVulkanRuntimeAndSpirvDxc => SpirvDxcSupported.Value && VulkanDeviceSupported.Value;

    private static bool ProbeSpirvDxc()
    {
        try
        {
            var compiler = new SpirvDxcShaderCompiler();
            _ = compiler.Compile(new ShaderCompileRequest(
                "VulkanProbe",
                "float4 MainVS(uint id : SV_VertexID) : SV_Position { return float4(0, 0, 0, 1); }",
                "MainVS",
                ShaderStage.Vertex));
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool ProbeVulkanDevice()
    {
        try
        {
            using var device = new VulkanRhiDevice(new VulkanRhiOptions
            {
                EnableValidation = false,
                RequireValidation = false,
                InitialWidth = 16,
                InitialHeight = 16,
            });
            return true;
        }
        catch
        {
            return false;
        }
    }
}
