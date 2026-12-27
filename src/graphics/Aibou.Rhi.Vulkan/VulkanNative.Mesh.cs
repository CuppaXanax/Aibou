using System.Runtime.InteropServices;

namespace Aibou.Rhi.Vulkan;

internal sealed unsafe partial class VulkanNative
{
    internal const uint MeshFeatures = 1000328000;
    internal const uint MeshProperties = 1000328001;
    internal const uint TaskStage = 0x40;
    internal const uint MeshStage = 0x80;
    internal delegate* unmanaged<nint, uint, uint, uint, void> CmdDrawMeshTasks;

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPhysicalDeviceMeshShaderFeaturesEXT
    {
        internal uint sType;
        internal void* pNext;
        internal uint taskShader, meshShader, multiviewMeshShader, primitiveFragmentShadingRateMeshShader, meshShaderQueries;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPhysicalDeviceMeshShaderPropertiesEXT
    {
        internal uint sType;
        internal void* pNext;
        internal MeshDispatchLimits task;
        internal fixed uint taskWorkgroupAndPayloadLimits[7];
        internal MeshDispatchLimits mesh;
        internal fixed uint meshWorkgroupOutputAndPreferenceLimits[21];
    }
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct MeshDispatchLimits(uint Total, uint X, uint Y, uint Z)
    {
        internal void Validate(uint x, uint y, uint z)
        {
            if (x > X || y > Y || z > Z || (z != 0 && (ulong)x * y > Total / z))
            {
                throw new ArgumentOutOfRangeException(nameof(x), "Mesh dispatch exceeds device workgroup limits.");
            }
        }
    }
}
