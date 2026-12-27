using System.Runtime.InteropServices;

namespace Aibou.Rhi.Vulkan;

internal sealed unsafe partial class VulkanNative : IDisposable
{
    internal const string SdkEnvironmentVariable = "VULKAN_SDK";

    // VkPhysicalDeviceProperties on the supported 64-bit ABI. Only the consumed fields are projected.
    [StructLayout(LayoutKind.Explicit, Size = 824)]
    internal struct PhysicalDeviceProperties
    {
        [FieldOffset(0)] internal uint ApiVersion;
        [FieldOffset(16)] internal uint DeviceType;
        [FieldOffset(20)] internal fixed byte DeviceName[256];
        [FieldOffset(320)] internal uint MaxUniformBufferRange;
        [FieldOffset(324)] internal uint MaxStorageBufferRange;
        [FieldOffset(328)] internal uint MaxPushConstantsSize;
        [FieldOffset(332)] internal uint MaxMemoryAllocationCount;
        [FieldOffset(616)] internal ulong MinUniformBufferOffsetAlignment;
        [FieldOffset(624)] internal ulong MinStorageBufferOffsetAlignment;
        [FieldOffset(720)] internal float TimestampPeriod;
        [FieldOffset(792)] internal ulong NonCoherentAtomSize;
    }

    internal const uint ApiVersion13 = (1u << 22) | (3u << 12);
    internal const uint ColorSpaceSrgbNonlinear = 0;
    internal const uint ColorSpaceExtendedSrgbLinear = 1000104002;
    internal const uint ColorSpaceHdr10St2084 = 1000104008;
    internal const uint StructureApplicationInfo = 0;
    internal const uint StructureInstanceCreateInfo = 1;
    internal const uint StructureDeviceQueueCreateInfo = 2;
    internal const uint StructureDeviceCreateInfo = 3;
    internal const uint StructureSemaphoreCreateInfo = 9;
    internal const uint StructureSwapchainCreateInfo = 1000001000;
    internal const uint StructurePresentInfo = 1000001001;
    internal const uint StructureWin32SurfaceCreateInfo = 1000009000;
    internal const uint StructureSemaphoreSubmitInfo = 1000314005;
    internal const uint StructureSubmitInfo2 = 1000314004;
    internal const uint StructureCommandBufferSubmitInfo = 1000314006;
    internal const uint StructurePhysicalDeviceFeatures2 = 1000059000;
    internal const uint StructurePhysicalDeviceProperties2 = 1000059001;
    internal const uint StructurePhysicalDeviceVulkan11Features = 49;
    internal const uint StructurePhysicalDeviceVulkan12Features = 51;
    internal const uint StructurePhysicalDeviceVulkan13Features = 53;
    internal const uint StructurePhysicalDeviceDescriptorIndexingProperties = 1000161002;
    internal const uint StructureDebugMessengerCreateInfo = 1000128004;
    internal const uint StructureCommandPoolCreateInfo = 39;
    internal const uint StructureCommandBufferAllocateInfo = 40;
    internal const uint StructureCommandBufferBeginInfo = 42;
    internal const uint StructureFenceCreateInfo = 8;
    internal const uint StructureBufferCreateInfo = 12;
    internal const uint StructureMemoryAllocateInfo = 5;
    internal const uint StructureMemoryDedicatedRequirements = 1000127000;
    internal const uint StructureMemoryDedicatedAllocateInfo = 1000127001;
    internal const uint StructureBufferMemoryRequirementsInfo2 = 1000146000;
    internal const uint StructureImageMemoryRequirementsInfo2 = 1000146001;
    internal const uint StructureMemoryRequirements2 = 1000146003;
    internal const uint StructureMappedMemoryRange = 6;
    internal const uint StructureImageCreateInfo = 14;
    internal const uint StructureImageViewCreateInfo = 15;
    internal const uint StructureBufferMemoryBarrier2 = 1000314001;
    internal const uint StructureImageMemoryBarrier2 = 1000314002;
    internal const uint StructureMemoryBarrier2 = 1000314000;
    internal const uint StructureDependencyInfo = 1000314003;
    internal const uint StructureRenderingInfo = 1000044000;
    internal const uint StructureRenderingAttachmentInfo = 1000044001;
    internal const uint StructureShaderModuleCreateInfo = 16;
    internal const uint StructurePipelineShaderStageCreateInfo = 18;
    internal const uint StructurePipelineVertexInputStateCreateInfo = 19;
    internal const uint StructurePipelineInputAssemblyStateCreateInfo = 20;
    internal const uint StructurePipelineViewportStateCreateInfo = 22;
    internal const uint StructurePipelineRasterizationStateCreateInfo = 23;
    internal const uint StructurePipelineMultisampleStateCreateInfo = 24;
    internal const uint StructurePipelineColorBlendStateCreateInfo = 26;
    internal const uint StructurePipelineDynamicStateCreateInfo = 27;
    internal const uint StructureGraphicsPipelineCreateInfo = 28;
    internal const uint StructureComputePipelineCreateInfo = 29;
    internal const uint StructurePipelineLayoutCreateInfo = 30;
    internal const uint StructureDescriptorSetLayoutCreateInfo = 32;
    internal const uint StructureDescriptorSetLayoutBindingFlagsCreateInfo = 1000161000;
    internal const uint StructureDescriptorPoolCreateInfo = 33;
    internal const uint StructureDescriptorSetAllocateInfo = 34;
    internal const uint StructureWriteDescriptorSet = 35;
    internal const uint StructurePipelineDepthStencilStateCreateInfo = 25;
    internal const uint StructureSamplerCreateInfo = 31;
    internal const uint StructureQueryPoolCreateInfo = 11;

    internal const int Success = 0;
    internal const int ErrorDeviceLost = -4;
    internal const uint QueueGraphics = 1;
    internal const uint QueueCompute = 2;
    internal const uint MemoryDeviceLocal = 1;
    internal const uint MemoryHostVisible = 2;
    internal const uint MemoryHostCoherent = 4;
    internal const uint MemoryHostCached = 8;
    internal const uint BufferTransferSrc = 1;
    internal const uint BufferTransferDst = 2;
    internal const uint BufferUniform = 16;
    internal const uint BufferStorage = 32;
    internal const uint BufferIndex = 64;
    internal const uint BufferVertex = 128;
    internal const uint BufferIndirect = 256;
    internal const uint ImageTransferSrc = 1;
    internal const uint ImageTransferDst = 2;
    internal const uint ImageSampled = 4;
    internal const uint ImageStorage = 8;
    internal const uint ImageColorAttachment = 16;
    internal const uint ImageDepthStencilAttachment = 32;
    internal const uint ImageAspectColor = 1;
    internal const uint ImageAspectDepth = 2;
    internal const uint ImageAspectStencil = 4;
    internal const uint ImageLayoutUndefined = 0;
    internal const uint ImageLayoutGeneral = 1;
    internal const uint ImageLayoutColorAttachment = 2;
    internal const uint ImageLayoutDepthStencilAttachment = 3;
    internal const uint ImageLayoutDepthStencilReadOnly = 4;
    internal const uint ImageLayoutShaderReadOnly = 5;
    internal const uint ImageLayoutTransferSrc = 6;
    internal const uint ImageLayoutTransferDst = 7;
    internal const uint ImageLayoutPresent = 1000001002;
    internal const uint PipelineStageColorOutput = 0x00000400;
    internal const uint PipelineStageTransfer = 0x00001000;
    internal const ulong PipelineStage2ColorOutput = 0x0000000000000400;
    internal const ulong PipelineStage2Transfer = 0x0000000000001000;
    internal const ulong PipelineStage2AllCommands = 0x0000000000010000;
    internal const ulong PipelineStage2BottomOfPipe = 0x0000000000002000;
    internal const ulong PipelineStage2DrawIndirect = 0x0000000000000002;
    internal const ulong PipelineStage2VertexInput = 0x0000000000000004;
    internal const ulong PipelineStage2VertexShader = 0x0000000000000008;
    internal const ulong PipelineStage2FragmentShader = 0x0000000000000080;
    internal const ulong PipelineStage2EarlyFragmentTests = 0x0000000000000100;
    internal const ulong PipelineStage2LateFragmentTests = 0x0000000000000200;
    internal const ulong PipelineStage2ComputeShader = 0x0000000000000800;
    internal const ulong Access2ColorAttachmentWrite = 0x0000000000000100;
    internal const ulong Access2ColorAttachmentRead = 0x0000000000000080;
    internal const ulong Access2DepthStencilAttachmentRead = 0x0000000000000200;
    internal const ulong Access2DepthStencilAttachmentWrite = 0x0000000000000400;
    internal const ulong Access2ShaderRead = 0x0000000000000020;
    internal const ulong Access2ShaderWrite = 0x0000000000000040;
    internal const ulong Access2IndirectCommandRead = 0x0000000000000001;
    internal const ulong Access2IndexRead = 0x0000000000000002;
    internal const ulong Access2VertexAttributeRead = 0x0000000000000004;
    internal const ulong Access2UniformRead = 0x0000000000000008;
    internal const ulong Access2TransferRead = 0x0000000000000800;
    internal const ulong Access2TransferWrite = 0x0000000000001000;
    internal const ulong Access2MemoryRead = 0x0000000000008000;
    internal const ulong Access2MemoryWrite = 0x0000000000010000;
    internal const uint CommandPoolResetCommandBuffer = 2;
    internal const uint CommandBufferOneTimeSubmit = 1;
    internal const uint CommandBufferLevelPrimary = 0;
    internal const uint SharingExclusive = 0;
    internal const uint ImageType2D = 1;
    internal const uint ImageViewType2D = 1;
    internal const uint ComponentSwizzleIdentity = 0;
    internal const uint ImageTilingOptimal = 0;
    internal const uint SampleCount1 = 1;
    internal const uint SampleCount2 = 2;
    internal const uint SampleCount4 = 4;
    internal const uint SampleCount8 = 8;
    internal const uint ImageCreateOptimal = 0;
    internal const uint AttachmentLoad = 0;
    internal const uint AttachmentClear = 1;
    internal const uint AttachmentStore = 0;
    internal const uint DescriptorUniformBufferDynamic = 8;
    internal const uint DescriptorUniformBuffer = 6;
    internal const uint DescriptorSampledImage = 2;
    internal const uint DescriptorStorageImage = 3;
    internal const uint DescriptorStorageBuffer = 7;
    internal const uint DescriptorStorageBufferDynamic = 9;
    internal const uint DescriptorSampler = 0;
    internal const uint DescriptorSetLayoutUpdateAfterBindPool = 2;
    internal const uint DescriptorBindingUpdateAfterBind = 1;
    internal const uint DescriptorBindingPartiallyBound = 4;
    internal const ulong PipelineStage2Host = 0x0000000000004000;
    internal const ulong Access2HostRead = 0x0000000000002000;
    internal const uint PipelineBindPointGraphics = 0;
    internal const uint PipelineBindPointCompute = 1;
    internal const uint PrimitiveTopologyTriangleList = 3;
    internal const uint PolygonModeFill = 0;
    internal const uint FrontFaceCounterClockwise = 0;
    internal const uint DynamicViewport = 0;
    internal const uint DynamicScissor = 1;
    internal const uint DynamicStencilReference = 8;
    internal const uint DynamicBlendConstants = 4;
    internal const uint ColorComponentAll = 15;
    internal const uint ImageCreateCubeCompatible = 0x10;
    internal const uint ImageViewType2DArray = 5;
    internal const uint ImageViewTypeCube = 3;
    internal const uint ImageViewTypeCubeArray = 6;
    internal const uint FilterNearest = 0;
    internal const uint FilterLinear = 1;
    internal const uint SamplerMipmapModeNearest = 0;
    internal const uint SamplerMipmapModeLinear = 1;
    internal const uint SamplerAddressModeRepeat = 0;
    internal const uint SamplerAddressModeMirroredRepeat = 1;
    internal const uint SamplerAddressModeClampToEdge = 2;
    internal const uint CompareOpNever = 0;
    internal const uint QueryTypeTimestamp = 2;
    internal const uint QueryResult64 = 1;
    internal const uint QueryResultWait = 2;

    private readonly nint _library;
    private readonly delegate* unmanaged<nint, byte*, nint> _getInstanceProcAddr;
    private delegate* unmanaged<nint, byte*, nint> _getDeviceProcAddr;
    private bool _disposed;

    internal nint Instance { get; set; }
    internal nint PhysicalDevice { get; set; }
    internal nint Device { get; set; }

    internal delegate* unmanaged<VkInstanceCreateInfo*, void*, nint*, int> CreateInstance;
    internal delegate* unmanaged<nint, void*, void> DestroyInstance;
    internal delegate* unmanaged<nint, uint*, nint*, int> EnumeratePhysicalDevices;
    internal delegate* unmanaged<nint, uint*, VkQueueFamilyProperties*, void> GetPhysicalDeviceQueueFamilyProperties;
    internal delegate* unmanaged<nint, uint, uint, uint, uint, uint, VkImageFormatProperties*, int> GetPhysicalDeviceImageFormatProperties;
    internal delegate* unmanaged<nint, void*, void> GetPhysicalDeviceProperties;
    internal delegate* unmanaged<nint, VkPhysicalDeviceProperties2*, void> GetPhysicalDeviceProperties2;
    internal delegate* unmanaged<nint, VkPhysicalDeviceMemoryProperties*, void> GetPhysicalDeviceMemoryProperties;
    internal delegate* unmanaged<nint, VkPhysicalDeviceFeatures2*, void> GetPhysicalDeviceFeatures2;
    internal delegate* unmanaged<nint, VkDeviceCreateInfo*, void*, nint*, int> CreateDevice;
    internal delegate* unmanaged<nint, void*, void> DestroyDevice;
    internal delegate* unmanaged<uint*, VkLayerProperties*, int> EnumerateInstanceLayerProperties;
    internal delegate* unmanaged<byte*, uint*, VkExtensionProperties*, int> EnumerateInstanceExtensionProperties;
    internal delegate* unmanaged<nint, byte*, uint*, VkExtensionProperties*, int> EnumerateDeviceExtensionProperties;
    internal delegate* unmanaged<nint, uint, ulong, uint*, int> GetPhysicalDeviceSurfaceSupport;
    internal delegate* unmanaged<nint, ulong, VkSurfaceCapabilities*, int> GetPhysicalDeviceSurfaceCapabilities;
    internal delegate* unmanaged<nint, ulong, uint*, VkSurfaceFormat*, int> GetPhysicalDeviceSurfaceFormats;
    internal delegate* unmanaged<nint, ulong, uint*, uint*, int> GetPhysicalDeviceSurfacePresentModes;
    internal delegate* unmanaged<nint, VkWin32SurfaceCreateInfo*, void*, ulong*, int> CreateWin32Surface;
    internal delegate* unmanaged<nint, ulong, void*, void> DestroySurface;
    internal delegate* unmanaged<nint, uint, uint, nint*, void> GetDeviceQueue;
    internal delegate* unmanaged<nint, VkDebugUtilsMessengerCreateInfo*, void*, ulong*, int> CreateDebugMessenger;
    internal delegate* unmanaged<nint, ulong, void*, void> DestroyDebugMessenger;
    internal delegate* unmanaged<nint, VkCommandPoolCreateInfo*, void*, ulong*, int> CreateCommandPool;
    internal delegate* unmanaged<nint, ulong, void*, void> DestroyCommandPool;
    internal delegate* unmanaged<nint, VkCommandBufferAllocateInfo*, nint*, int> AllocateCommandBuffers;
    internal delegate* unmanaged<nint, ulong, uint, int> ResetCommandPool;
    internal delegate* unmanaged<nint, VkCommandBufferBeginInfo*, int> BeginCommandBuffer;
    internal delegate* unmanaged<nint, int> EndCommandBuffer;
    internal delegate* unmanaged<nint, VkFenceCreateInfo*, void*, ulong*, int> CreateFence;
    internal delegate* unmanaged<nint, ulong, void*, void> DestroyFence;
    internal delegate* unmanaged<nint, uint, ulong*, uint, ulong, int> WaitForFences;
    internal delegate* unmanaged<nint, uint, ulong*, int> ResetFences;
    internal delegate* unmanaged<nint, uint, VkSubmitInfo2*, ulong, int> QueueSubmit2;
    internal delegate* unmanaged<nint, int> QueueWaitIdle;
    internal delegate* unmanaged<nint, int> DeviceWaitIdle;
    internal delegate* unmanaged<nint, VkSemaphoreCreateInfo*, void*, ulong*, int> CreateSemaphore;
    internal delegate* unmanaged<nint, ulong, void*, void> DestroySemaphore;
    internal delegate* unmanaged<nint, VkSwapchainCreateInfo*, void*, ulong*, int> CreateSwapchain;
    internal delegate* unmanaged<nint, ulong, void*, void> DestroySwapchain;
    internal delegate* unmanaged<nint, ulong, uint*, ulong*, int> GetSwapchainImages;
    internal delegate* unmanaged<nint, ulong, ulong, ulong, ulong, uint*, int> AcquireNextImage;
    internal delegate* unmanaged<nint, VkPresentInfo*, int> QueuePresent;
    internal delegate* unmanaged<nint, VkBufferCreateInfo*, void*, ulong*, int> CreateBuffer;
    internal delegate* unmanaged<nint, VkResourceMemoryRequirementsInfo2*, VkMemoryRequirements2*, void> GetBufferMemoryRequirements2;
    internal delegate* unmanaged<nint, VkMemoryAllocateInfo*, void*, ulong*, int> AllocateMemory;
    internal delegate* unmanaged<nint, ulong, ulong, ulong, int> BindBufferMemory;
    internal delegate* unmanaged<nint, ulong, ulong, ulong, uint, void**, int> MapMemory;
    internal delegate* unmanaged<nint, uint, VkMappedMemoryRange*, int> FlushMappedMemoryRanges;
    internal delegate* unmanaged<nint, uint, VkMappedMemoryRange*, int> InvalidateMappedMemoryRanges;
    internal delegate* unmanaged<nint, ulong, void> UnmapMemory;
    internal delegate* unmanaged<nint, ulong, void*, void> FreeMemory;
    internal delegate* unmanaged<nint, ulong, void*, void> DestroyBuffer;
    internal delegate* unmanaged<nint, VkImageCreateInfo*, void*, ulong*, int> CreateImage;
    internal delegate* unmanaged<nint, VkResourceMemoryRequirementsInfo2*, VkMemoryRequirements2*, void> GetImageMemoryRequirements2;
    internal delegate* unmanaged<nint, ulong, ulong, ulong, int> BindImageMemory;
    internal delegate* unmanaged<nint, ulong, void*, void> DestroyImage;
    internal delegate* unmanaged<nint, VkImageViewCreateInfo*, void*, ulong*, int> CreateImageView;
    internal delegate* unmanaged<nint, ulong, void*, void> DestroyImageView;
    internal delegate* unmanaged<nint, VkShaderModuleCreateInfo*, void*, ulong*, int> CreateShaderModule;
    internal delegate* unmanaged<nint, ulong, void*, void> DestroyShaderModule;
    internal delegate* unmanaged<nint, VkDescriptorSetLayoutCreateInfo*, void*, ulong*, int> CreateDescriptorSetLayout;
    internal delegate* unmanaged<nint, ulong, void*, void> DestroyDescriptorSetLayout;
    internal delegate* unmanaged<nint, VkPipelineLayoutCreateInfo*, void*, ulong*, int> CreatePipelineLayout;
    internal delegate* unmanaged<nint, ulong, void*, void> DestroyPipelineLayout;
    internal delegate* unmanaged<nint, VkDescriptorPoolCreateInfo*, void*, ulong*, int> CreateDescriptorPool;
    internal delegate* unmanaged<nint, ulong, void*, void> DestroyDescriptorPool;
    internal delegate* unmanaged<nint, ulong, uint, int> ResetDescriptorPool;
    internal delegate* unmanaged<nint, VkDescriptorSetAllocateInfo*, ulong*, int> AllocateDescriptorSets;
    internal delegate* unmanaged<nint, uint, VkWriteDescriptorSet*, uint, void*, void> UpdateDescriptorSets;
    internal delegate* unmanaged<nint, ulong, uint, VkGraphicsPipelineCreateInfo*, void*, ulong*, int> CreateGraphicsPipelines;
    internal delegate* unmanaged<nint, ulong, void*, void> DestroyPipeline;
    internal delegate* unmanaged<nint, ulong, uint, VkComputePipelineCreateInfo*, void*, ulong*, int> CreateComputePipelines;
    internal delegate* unmanaged<nint, VkSamplerCreateInfo*, void*, ulong*, int> CreateSampler;
    internal delegate* unmanaged<nint, ulong, void*, void> DestroySampler;
    internal delegate* unmanaged<nint, VkQueryPoolCreateInfo*, void*, ulong*, int> CreateQueryPool;
    internal delegate* unmanaged<nint, ulong, void*, void> DestroyQueryPool;
    internal delegate* unmanaged<nint, ulong, uint, uint, void> CmdResetQueryPool;
    internal delegate* unmanaged<nint, ulong, ulong, uint, void> CmdWriteTimestamp2;
    internal delegate* unmanaged<nint, ulong, uint, uint, ulong, void*, ulong, uint, int> GetQueryPoolResults;
    internal delegate* unmanaged<nint, VkDependencyInfo*, void> CmdPipelineBarrier2;
    internal delegate* unmanaged<nint, VkRenderingInfo*, void> CmdBeginRendering;
    internal delegate* unmanaged<nint, void> CmdEndRendering;
    internal delegate* unmanaged<nint, uint, ulong, uint, uint, ulong*, uint, uint*, void> CmdBindDescriptorSets;
    internal delegate* unmanaged<nint, uint, ulong, void> CmdBindPipeline;
    internal delegate* unmanaged<nint, uint, uint, void> CmdSetStencilReference;
    internal delegate* unmanaged<nint, float*, void> CmdSetBlendConstants;
    internal delegate* unmanaged<nint, uint, uint, VkViewport*, void> CmdSetViewport;
    internal delegate* unmanaged<nint, uint, uint, VkRect2D*, void> CmdSetScissor;
    internal delegate* unmanaged<nint, uint, uint, ulong*, ulong*, void> CmdBindVertexBuffers;
    internal delegate* unmanaged<nint, ulong, ulong, uint, void> CmdBindIndexBuffer;
    internal delegate* unmanaged<nint, ulong, uint, uint, uint, void*, void> CmdPushConstants;
    internal delegate* unmanaged<nint, uint, uint, uint, uint, void> CmdDraw;
    internal delegate* unmanaged<nint, uint, uint, uint, int, uint, void> CmdDrawIndexed;
    internal delegate* unmanaged<nint, uint, VkClearAttachment*, uint, VkClearRect*, void> CmdClearAttachments;
    internal delegate* unmanaged<nint, ulong, uint, ulong, uint, VkBufferImageCopy*, void> CmdCopyImageToBuffer;
    internal delegate* unmanaged<nint, ulong, ulong, uint, VkBufferCopy*, void> CmdCopyBuffer;
    internal delegate* unmanaged<nint, ulong, ulong, uint, uint, VkBufferImageCopy*, void> CmdCopyBufferToImage;
    internal delegate* unmanaged<nint, ulong, uint, ulong, uint, uint, VkImageCopy*, void> CmdCopyImage;
    internal delegate* unmanaged<nint, ulong, uint, ulong, uint, uint, VkImageResolve*, void> CmdResolveImage;
    internal delegate* unmanaged<nint, ulong, uint, ulong, uint, uint, VkImageBlit*, uint, void> CmdBlitImage;
    internal delegate* unmanaged<nint, ulong, ulong, uint, uint, void> CmdDrawIndirect;
    internal delegate* unmanaged<nint, ulong, ulong, uint, uint, void> CmdDrawIndexedIndirect;
    internal delegate* unmanaged<nint, uint, uint, uint, void> CmdDispatch;
    internal delegate* unmanaged<nint, ulong, ulong, void> CmdDispatchIndirect;

    internal VulkanNative()
    {
        string? sdk = Environment.GetEnvironmentVariable(SdkEnvironmentVariable);
        List<string> candidates = [];
        if (OperatingSystem.IsWindows())
        {
            candidates.Add(Path.Combine(sdk ?? string.Empty, "Bin", "vulkan-1.dll"));
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "vulkan-1.dll"));
            if (RuntimeInformation.ProcessArchitecture == Architecture.Arm64)
            {
                string winSxs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "WinSxS");
                if (Directory.Exists(winSxs))
                {
                    candidates.AddRange(Directory.EnumerateDirectories(winSxs, "arm64_microsoft-windows-vulkan-loader_*")
                        .Select(directory => Path.Combine(directory, "vulkan-1.dll")));
                }
            }

            candidates.Add("vulkan-1.dll");
        }
        else if (OperatingSystem.IsLinux())
        {
            candidates.Add(Path.Combine(sdk ?? string.Empty, "lib", "libvulkan.so.1"));
            candidates.Add("libvulkan.so.1");
            candidates.Add("libvulkan.so");
        }
        else
        {
            candidates.Add("vulkan");
        }
        nint library = 0;
        foreach (string candidate in candidates)
        {
            if (NativeLibrary.TryLoad(candidate, out library))
            {
                break;
            }
        }

        if (library == 0)
        {
            throw new DllNotFoundException($"Unable to load Vulkan loader ({string.Join(", ", candidates)}).");
        }

        _library = library;
        _getInstanceProcAddr = (delegate* unmanaged<nint, byte*, nint>)NativeLibrary.GetExport(library, "vkGetInstanceProcAddr");
        CreateInstance = (delegate* unmanaged<VkInstanceCreateInfo*, void*, nint*, int>)GetGlobal("vkCreateInstance");
        EnumerateInstanceLayerProperties = (delegate* unmanaged<uint*, VkLayerProperties*, int>)GetGlobal("vkEnumerateInstanceLayerProperties");
        EnumerateInstanceExtensionProperties = (delegate* unmanaged<byte*, uint*, VkExtensionProperties*, int>)GetGlobal("vkEnumerateInstanceExtensionProperties");
    }

    internal void LoadInstanceFunctions()
    {
        DestroyInstance = (delegate* unmanaged<nint, void*, void>)GetInstance("vkDestroyInstance");
        EnumeratePhysicalDevices = (delegate* unmanaged<nint, uint*, nint*, int>)GetInstance("vkEnumeratePhysicalDevices");
        GetPhysicalDeviceQueueFamilyProperties = (delegate* unmanaged<nint, uint*, VkQueueFamilyProperties*, void>)GetInstance("vkGetPhysicalDeviceQueueFamilyProperties");
        GetPhysicalDeviceImageFormatProperties = (delegate* unmanaged<nint, uint, uint, uint, uint, uint, VkImageFormatProperties*, int>)GetInstance("vkGetPhysicalDeviceImageFormatProperties");
        GetPhysicalDeviceProperties = (delegate* unmanaged<nint, void*, void>)GetInstance("vkGetPhysicalDeviceProperties");
        GetPhysicalDeviceProperties2 = (delegate* unmanaged<nint, VkPhysicalDeviceProperties2*, void>)GetInstance("vkGetPhysicalDeviceProperties2");
        GetPhysicalDeviceMemoryProperties = (delegate* unmanaged<nint, VkPhysicalDeviceMemoryProperties*, void>)GetInstance("vkGetPhysicalDeviceMemoryProperties");
        GetPhysicalDeviceFeatures2 = (delegate* unmanaged<nint, VkPhysicalDeviceFeatures2*, void>)GetInstance("vkGetPhysicalDeviceFeatures2");
        CreateDevice = (delegate* unmanaged<nint, VkDeviceCreateInfo*, void*, nint*, int>)GetInstance("vkCreateDevice");
        DestroyDevice = (delegate* unmanaged<nint, void*, void>)GetInstance("vkDestroyDevice");
        _getDeviceProcAddr = (delegate* unmanaged<nint, byte*, nint>)GetInstance("vkGetDeviceProcAddr");
        CreateDebugMessenger = (delegate* unmanaged<nint, VkDebugUtilsMessengerCreateInfo*, void*, ulong*, int>)GetInstance("vkCreateDebugUtilsMessengerEXT", required: false);
        DestroyDebugMessenger = (delegate* unmanaged<nint, ulong, void*, void>)GetInstance("vkDestroyDebugUtilsMessengerEXT", required: false);
        EnumerateDeviceExtensionProperties = (delegate* unmanaged<nint, byte*, uint*, VkExtensionProperties*, int>)GetInstance("vkEnumerateDeviceExtensionProperties");
        GetPhysicalDeviceSurfaceSupport = (delegate* unmanaged<nint, uint, ulong, uint*, int>)GetInstance("vkGetPhysicalDeviceSurfaceSupportKHR", required: false);
        GetPhysicalDeviceSurfaceCapabilities = (delegate* unmanaged<nint, ulong, VkSurfaceCapabilities*, int>)GetInstance("vkGetPhysicalDeviceSurfaceCapabilitiesKHR", required: false);
        GetPhysicalDeviceSurfaceFormats = (delegate* unmanaged<nint, ulong, uint*, VkSurfaceFormat*, int>)GetInstance("vkGetPhysicalDeviceSurfaceFormatsKHR", required: false);
        GetPhysicalDeviceSurfacePresentModes = (delegate* unmanaged<nint, ulong, uint*, uint*, int>)GetInstance("vkGetPhysicalDeviceSurfacePresentModesKHR", required: false);
        DestroySurface = (delegate* unmanaged<nint, ulong, void*, void>)GetInstance("vkDestroySurfaceKHR", required: false);
        CreateWin32Surface = (delegate* unmanaged<nint, VkWin32SurfaceCreateInfo*, void*, ulong*, int>)GetInstance("vkCreateWin32SurfaceKHR", required: false);
    }

    internal void LoadDeviceFunctions()
    {
        GetDeviceQueue = (delegate* unmanaged<nint, uint, uint, nint*, void>)GetDevice("vkGetDeviceQueue");
        CreateCommandPool = (delegate* unmanaged<nint, VkCommandPoolCreateInfo*, void*, ulong*, int>)GetDevice("vkCreateCommandPool");
        DestroyCommandPool = (delegate* unmanaged<nint, ulong, void*, void>)GetDevice("vkDestroyCommandPool");
        AllocateCommandBuffers = (delegate* unmanaged<nint, VkCommandBufferAllocateInfo*, nint*, int>)GetDevice("vkAllocateCommandBuffers");
        ResetCommandPool = (delegate* unmanaged<nint, ulong, uint, int>)GetDevice("vkResetCommandPool");
        BeginCommandBuffer = (delegate* unmanaged<nint, VkCommandBufferBeginInfo*, int>)GetDevice("vkBeginCommandBuffer");
        EndCommandBuffer = (delegate* unmanaged<nint, int>)GetDevice("vkEndCommandBuffer");
        CreateFence = (delegate* unmanaged<nint, VkFenceCreateInfo*, void*, ulong*, int>)GetDevice("vkCreateFence");
        DestroyFence = (delegate* unmanaged<nint, ulong, void*, void>)GetDevice("vkDestroyFence");
        WaitForFences = (delegate* unmanaged<nint, uint, ulong*, uint, ulong, int>)GetDevice("vkWaitForFences");
        ResetFences = (delegate* unmanaged<nint, uint, ulong*, int>)GetDevice("vkResetFences");
        QueueSubmit2 = (delegate* unmanaged<nint, uint, VkSubmitInfo2*, ulong, int>)GetDevice("vkQueueSubmit2");
        QueueWaitIdle = (delegate* unmanaged<nint, int>)GetDevice("vkQueueWaitIdle");
        DeviceWaitIdle = (delegate* unmanaged<nint, int>)GetDevice("vkDeviceWaitIdle");
        CreateSemaphore = (delegate* unmanaged<nint, VkSemaphoreCreateInfo*, void*, ulong*, int>)GetDevice("vkCreateSemaphore", required: false);
        DestroySemaphore = (delegate* unmanaged<nint, ulong, void*, void>)GetDevice("vkDestroySemaphore", required: false);
        CreateSwapchain = (delegate* unmanaged<nint, VkSwapchainCreateInfo*, void*, ulong*, int>)GetDevice("vkCreateSwapchainKHR", required: false);
        DestroySwapchain = (delegate* unmanaged<nint, ulong, void*, void>)GetDevice("vkDestroySwapchainKHR", required: false);
        GetSwapchainImages = (delegate* unmanaged<nint, ulong, uint*, ulong*, int>)GetDevice("vkGetSwapchainImagesKHR", required: false);
        AcquireNextImage = (delegate* unmanaged<nint, ulong, ulong, ulong, ulong, uint*, int>)GetDevice("vkAcquireNextImageKHR", required: false);
        QueuePresent = (delegate* unmanaged<nint, VkPresentInfo*, int>)GetDevice("vkQueuePresentKHR", required: false);
        CreateBuffer = (delegate* unmanaged<nint, VkBufferCreateInfo*, void*, ulong*, int>)GetDevice("vkCreateBuffer");
        GetBufferMemoryRequirements2 = (delegate* unmanaged<nint, VkResourceMemoryRequirementsInfo2*, VkMemoryRequirements2*, void>)GetDevice("vkGetBufferMemoryRequirements2");
        AllocateMemory = (delegate* unmanaged<nint, VkMemoryAllocateInfo*, void*, ulong*, int>)GetDevice("vkAllocateMemory");
        BindBufferMemory = (delegate* unmanaged<nint, ulong, ulong, ulong, int>)GetDevice("vkBindBufferMemory");
        MapMemory = (delegate* unmanaged<nint, ulong, ulong, ulong, uint, void**, int>)GetDevice("vkMapMemory");
        FlushMappedMemoryRanges = (delegate* unmanaged<nint, uint, VkMappedMemoryRange*, int>)GetDevice("vkFlushMappedMemoryRanges");
        InvalidateMappedMemoryRanges = (delegate* unmanaged<nint, uint, VkMappedMemoryRange*, int>)GetDevice("vkInvalidateMappedMemoryRanges");
        UnmapMemory = (delegate* unmanaged<nint, ulong, void>)GetDevice("vkUnmapMemory");
        FreeMemory = (delegate* unmanaged<nint, ulong, void*, void>)GetDevice("vkFreeMemory");
        DestroyBuffer = (delegate* unmanaged<nint, ulong, void*, void>)GetDevice("vkDestroyBuffer");
        CreateImage = (delegate* unmanaged<nint, VkImageCreateInfo*, void*, ulong*, int>)GetDevice("vkCreateImage");
        GetImageMemoryRequirements2 = (delegate* unmanaged<nint, VkResourceMemoryRequirementsInfo2*, VkMemoryRequirements2*, void>)GetDevice("vkGetImageMemoryRequirements2");
        BindImageMemory = (delegate* unmanaged<nint, ulong, ulong, ulong, int>)GetDevice("vkBindImageMemory");
        DestroyImage = (delegate* unmanaged<nint, ulong, void*, void>)GetDevice("vkDestroyImage");
        CreateImageView = (delegate* unmanaged<nint, VkImageViewCreateInfo*, void*, ulong*, int>)GetDevice("vkCreateImageView");
        DestroyImageView = (delegate* unmanaged<nint, ulong, void*, void>)GetDevice("vkDestroyImageView");
        CreateShaderModule = (delegate* unmanaged<nint, VkShaderModuleCreateInfo*, void*, ulong*, int>)GetDevice("vkCreateShaderModule");
        DestroyShaderModule = (delegate* unmanaged<nint, ulong, void*, void>)GetDevice("vkDestroyShaderModule");
        CreateDescriptorSetLayout = (delegate* unmanaged<nint, VkDescriptorSetLayoutCreateInfo*, void*, ulong*, int>)GetDevice("vkCreateDescriptorSetLayout");
        DestroyDescriptorSetLayout = (delegate* unmanaged<nint, ulong, void*, void>)GetDevice("vkDestroyDescriptorSetLayout");
        CreatePipelineLayout = (delegate* unmanaged<nint, VkPipelineLayoutCreateInfo*, void*, ulong*, int>)GetDevice("vkCreatePipelineLayout");
        DestroyPipelineLayout = (delegate* unmanaged<nint, ulong, void*, void>)GetDevice("vkDestroyPipelineLayout");
        CreateDescriptorPool = (delegate* unmanaged<nint, VkDescriptorPoolCreateInfo*, void*, ulong*, int>)GetDevice("vkCreateDescriptorPool");
        DestroyDescriptorPool = (delegate* unmanaged<nint, ulong, void*, void>)GetDevice("vkDestroyDescriptorPool");
        ResetDescriptorPool = (delegate* unmanaged<nint, ulong, uint, int>)GetDevice("vkResetDescriptorPool");
        AllocateDescriptorSets = (delegate* unmanaged<nint, VkDescriptorSetAllocateInfo*, ulong*, int>)GetDevice("vkAllocateDescriptorSets");
        UpdateDescriptorSets = (delegate* unmanaged<nint, uint, VkWriteDescriptorSet*, uint, void*, void>)GetDevice("vkUpdateDescriptorSets");
        CreateGraphicsPipelines = (delegate* unmanaged<nint, ulong, uint, VkGraphicsPipelineCreateInfo*, void*, ulong*, int>)GetDevice("vkCreateGraphicsPipelines");
        DestroyPipeline = (delegate* unmanaged<nint, ulong, void*, void>)GetDevice("vkDestroyPipeline");
        CreateComputePipelines = (delegate* unmanaged<nint, ulong, uint, VkComputePipelineCreateInfo*, void*, ulong*, int>)GetDevice("vkCreateComputePipelines");
        CreateSampler = (delegate* unmanaged<nint, VkSamplerCreateInfo*, void*, ulong*, int>)GetDevice("vkCreateSampler");
        DestroySampler = (delegate* unmanaged<nint, ulong, void*, void>)GetDevice("vkDestroySampler");
        CreateQueryPool = (delegate* unmanaged<nint, VkQueryPoolCreateInfo*, void*, ulong*, int>)GetDevice("vkCreateQueryPool");
        DestroyQueryPool = (delegate* unmanaged<nint, ulong, void*, void>)GetDevice("vkDestroyQueryPool");
        CmdResetQueryPool = (delegate* unmanaged<nint, ulong, uint, uint, void>)GetDevice("vkCmdResetQueryPool");
        CmdWriteTimestamp2 = (delegate* unmanaged<nint, ulong, ulong, uint, void>)GetDevice("vkCmdWriteTimestamp2");
        GetQueryPoolResults = (delegate* unmanaged<nint, ulong, uint, uint, ulong, void*, ulong, uint, int>)GetDevice("vkGetQueryPoolResults");
        CmdPipelineBarrier2 = (delegate* unmanaged<nint, VkDependencyInfo*, void>)GetDevice("vkCmdPipelineBarrier2");
        CmdBeginRendering = (delegate* unmanaged<nint, VkRenderingInfo*, void>)GetDevice("vkCmdBeginRendering");
        CmdEndRendering = (delegate* unmanaged<nint, void>)GetDevice("vkCmdEndRendering");
        CmdBindDescriptorSets = (delegate* unmanaged<nint, uint, ulong, uint, uint, ulong*, uint, uint*, void>)GetDevice("vkCmdBindDescriptorSets");
        CmdBindPipeline = (delegate* unmanaged<nint, uint, ulong, void>)GetDevice("vkCmdBindPipeline");
        CmdSetStencilReference = (delegate* unmanaged<nint, uint, uint, void>)GetDevice("vkCmdSetStencilReference");
        CmdSetBlendConstants = (delegate* unmanaged<nint, float*, void>)GetDevice("vkCmdSetBlendConstants");
        CmdSetViewport = (delegate* unmanaged<nint, uint, uint, VkViewport*, void>)GetDevice("vkCmdSetViewport");
        CmdSetScissor = (delegate* unmanaged<nint, uint, uint, VkRect2D*, void>)GetDevice("vkCmdSetScissor");
        CmdBindVertexBuffers = (delegate* unmanaged<nint, uint, uint, ulong*, ulong*, void>)GetDevice("vkCmdBindVertexBuffers");
        CmdBindIndexBuffer = (delegate* unmanaged<nint, ulong, ulong, uint, void>)GetDevice("vkCmdBindIndexBuffer");
        CmdPushConstants = (delegate* unmanaged<nint, ulong, uint, uint, uint, void*, void>)GetDevice("vkCmdPushConstants");
        CmdDraw = (delegate* unmanaged<nint, uint, uint, uint, uint, void>)GetDevice("vkCmdDraw");
        CmdDrawIndexed = (delegate* unmanaged<nint, uint, uint, uint, int, uint, void>)GetDevice("vkCmdDrawIndexed");
        CmdDrawMeshTasks = (delegate* unmanaged<nint, uint, uint, uint, void>)GetDevice("vkCmdDrawMeshTasksEXT", required: false);
        CmdClearAttachments = (delegate* unmanaged<nint, uint, VkClearAttachment*, uint, VkClearRect*, void>)GetDevice("vkCmdClearAttachments");
        CmdCopyImageToBuffer = (delegate* unmanaged<nint, ulong, uint, ulong, uint, VkBufferImageCopy*, void>)GetDevice("vkCmdCopyImageToBuffer");
        CmdCopyBuffer = (delegate* unmanaged<nint, ulong, ulong, uint, VkBufferCopy*, void>)GetDevice("vkCmdCopyBuffer");
        CmdCopyBufferToImage = (delegate* unmanaged<nint, ulong, ulong, uint, uint, VkBufferImageCopy*, void>)GetDevice("vkCmdCopyBufferToImage");
        CmdCopyImage = (delegate* unmanaged<nint, ulong, uint, ulong, uint, uint, VkImageCopy*, void>)GetDevice("vkCmdCopyImage");
        CmdResolveImage = (delegate* unmanaged<nint, ulong, uint, ulong, uint, uint, VkImageResolve*, void>)GetDevice("vkCmdResolveImage");
        CmdBlitImage = (delegate* unmanaged<nint, ulong, uint, ulong, uint, uint, VkImageBlit*, uint, void>)GetDevice("vkCmdBlitImage");
        CmdDrawIndirect = (delegate* unmanaged<nint, ulong, ulong, uint, uint, void>)GetDevice("vkCmdDrawIndirect");
        CmdDrawIndexedIndirect = (delegate* unmanaged<nint, ulong, ulong, uint, uint, void>)GetDevice("vkCmdDrawIndexedIndirect");
        CmdDispatch = (delegate* unmanaged<nint, uint, uint, uint, void>)GetDevice("vkCmdDispatch");
        CmdDispatchIndirect = (delegate* unmanaged<nint, ulong, ulong, void>)GetDevice("vkCmdDispatchIndirect");
    }

    internal static int FindMemoryType(uint typeBits, uint required, uint preferred, VkPhysicalDeviceMemoryProperties properties)
    {
        int fallback = -1;
        for (uint index = 0; index < properties.MemoryTypeCount; index++)
        {
            if ((typeBits & (1u << (int)index)) == 0)
            {
                continue;
            }

            uint flags = properties.GetMemoryTypeFlags((int)index);
            if ((flags & required) != required)
            {
                continue;
            }

            if ((flags & preferred) == preferred)
            {
                return (int)index;
            }

            fallback = (int)index;
        }

        return fallback >= 0 ? fallback : throw new InvalidOperationException("No compatible Vulkan memory type was found.");
    }

    internal static void Check(int result, string operation)
    {
        if (result != Success)
        {
            throw new InvalidOperationException($"Vulkan {operation} failed with VkResult {result}.");
        }
    }

    private nint GetGlobal(string name)
    {
        byte* symbol = NullTerminated(name);
        try
        {
            return GetProc(_getInstanceProcAddr(0, symbol), name: name);
        }
        finally
        {
            NativeMemory.Free(symbol);
        }
    }

    private nint GetInstance(string name, bool required = true)
    {
        byte* symbol = NullTerminated(name);
        try
        {
            return GetProc(_getInstanceProcAddr(Instance, symbol), required, name);
        }
        finally
        {
            NativeMemory.Free(symbol);
        }
    }

    private nint GetDevice(string name, bool required = true)
    {
        byte* symbol = NullTerminated(name);
        try
        {
            return GetProc(_getDeviceProcAddr(Device, symbol), required, name);
        }
        finally
        {
            NativeMemory.Free(symbol);
        }
    }

    private static nint GetProc(nint address, bool required = true, string name = "global Vulkan entry point")
    {
        if (address == 0 && required)
        {
            throw new EntryPointNotFoundException($"The Vulkan loader does not expose {name}.");
        }

        return address;
    }

    private static byte* NullTerminated(string value)
    {
        byte[] bytes = System.Text.Encoding.ASCII.GetBytes(value + '\0');
        byte* result = (byte*)NativeMemory.Alloc((nuint)bytes.Length);
        bytes.AsSpan().CopyTo(new Span<byte>(result, bytes.Length));
        return result;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        NativeLibrary.Free(_library);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkApplicationInfo
    {
        internal uint sType;
        internal void* pNext;
        internal byte* pApplicationName;
        internal uint applicationVersion;
        internal byte* pEngineName;
        internal uint engineVersion;
        internal uint apiVersion;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkInstanceCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal VkApplicationInfo* pApplicationInfo;
        internal uint enabledLayerCount;
        internal byte** ppEnabledLayerNames;
        internal uint enabledExtensionCount;
        internal byte** ppEnabledExtensionNames;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkWin32SurfaceCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal nint hinstance;
        internal nint hwnd;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkSurfaceCapabilities
    {
        internal uint minImageCount;
        internal uint maxImageCount;
        internal VkExtent2D currentExtent;
        internal VkExtent2D minImageExtent;
        internal VkExtent2D maxImageExtent;
        internal uint maxImageArrayLayers;
        internal uint supportedTransforms;
        internal uint currentTransform;
        internal uint supportedCompositeAlpha;
        internal uint supportedUsageFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkSurfaceFormat
    {
        internal uint format;
        internal uint colorSpace;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkSwapchainCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal ulong surface;
        internal uint minImageCount;
        internal uint imageFormat;
        internal uint imageColorSpace;
        internal VkExtent2D imageExtent;
        internal uint imageArrayLayers;
        internal uint imageUsage;
        internal uint imageSharingMode;
        internal uint queueFamilyIndexCount;
        internal uint* pQueueFamilyIndices;
        internal uint preTransform;
        internal uint compositeAlpha;
        internal uint presentMode;
        internal uint clipped;
        internal ulong oldSwapchain;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPresentInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint waitSemaphoreCount;
        internal ulong* pWaitSemaphores;
        internal uint swapchainCount;
        internal ulong* pSwapchains;
        internal uint* pImageIndices;
        internal int* pResults;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkDeviceQueueCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal uint queueFamilyIndex;
        internal uint queueCount;
        internal float* pQueuePriorities;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPhysicalDeviceVulkan13Features
    {
        internal uint sType;
        internal void* pNext;
        internal uint robustImageAccess;
        internal uint inlineUniformBlock;
        internal uint descriptorBindingInlineUniformBlockUpdateAfterBind;
        internal uint pipelineCreationCacheControl;
        internal uint privateData;
        internal uint shaderDemoteToHelperInvocation;
        internal uint shaderTerminateInvocation;
        internal uint subgroupSizeControl;
        internal uint computeFullSubgroups;
        internal uint synchronization2;
        internal uint textureCompressionASTC_HDR;
        internal uint shaderZeroInitializeWorkgroupMemory;
        internal uint dynamicRendering;
        internal uint shaderIntegerDotProduct;
        internal uint maintenance4;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPhysicalDeviceVulkan11Features
    {
        internal uint sType;
        internal void* pNext;
        internal uint storageBuffer16BitAccess;
        internal uint uniformAndStorageBuffer16BitAccess;
        internal uint storagePushConstant16;
        internal uint storageInputOutput16;
        internal uint multiview;
        internal uint multiviewGeometryShader;
        internal uint multiviewTessellationShader;
        internal uint variablePointersStorageBuffer;
        internal uint variablePointers;
        internal uint protectedMemory;
        internal uint samplerYcbcrConversion;
        internal uint shaderDrawParameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPhysicalDeviceVulkan12Features
    {
        internal uint sType;
        internal void* pNext;
        internal uint samplerMirrorClampToEdge;
        internal uint drawIndirectCount;
        internal uint storageBuffer8BitAccess;
        internal uint uniformAndStorageBuffer8BitAccess;
        internal uint storagePushConstant8;
        internal uint shaderBufferInt64Atomics;
        internal uint shaderSharedInt64Atomics;
        internal uint shaderFloat16;
        internal uint shaderInt8;
        internal uint descriptorIndexing;
        internal uint shaderInputAttachmentArrayDynamicIndexing;
        internal uint shaderUniformTexelBufferArrayDynamicIndexing;
        internal uint shaderStorageTexelBufferArrayDynamicIndexing;
        internal uint shaderUniformBufferArrayNonUniformIndexing;
        internal uint shaderSampledImageArrayNonUniformIndexing;
        internal uint shaderStorageBufferArrayNonUniformIndexing;
        internal uint shaderStorageImageArrayNonUniformIndexing;
        internal uint shaderInputAttachmentArrayNonUniformIndexing;
        internal uint shaderUniformTexelBufferArrayNonUniformIndexing;
        internal uint shaderStorageTexelBufferArrayNonUniformIndexing;
        internal uint descriptorBindingUniformBufferUpdateAfterBind;
        internal uint descriptorBindingSampledImageUpdateAfterBind;
        internal uint descriptorBindingStorageImageUpdateAfterBind;
        internal uint descriptorBindingStorageBufferUpdateAfterBind;
        internal uint descriptorBindingUniformTexelBufferUpdateAfterBind;
        internal uint descriptorBindingStorageTexelBufferUpdateAfterBind;
        internal uint descriptorBindingUpdateUnusedWhilePending;
        internal uint descriptorBindingPartiallyBound;
        internal uint descriptorBindingVariableDescriptorCount;
        internal uint runtimeDescriptorArray;
        internal uint samplerFilterMinmax;
        internal uint scalarBlockLayout;
        internal uint imagelessFramebuffer;
        internal uint uniformBufferStandardLayout;
        internal uint shaderSubgroupExtendedTypes;
        internal uint separateDepthStencilLayouts;
        internal uint hostQueryReset;
        internal uint timelineSemaphore;
        internal uint bufferDeviceAddress;
        internal uint bufferDeviceAddressCaptureReplay;
        internal uint bufferDeviceAddressMultiDevice;
        internal uint vulkanMemoryModel;
        internal uint vulkanMemoryModelDeviceScope;
        internal uint vulkanMemoryModelAvailabilityVisibilityChains;
        internal uint shaderOutputViewportIndex;
        internal uint shaderOutputLayer;
        internal uint subgroupBroadcastDynamicId;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPhysicalDeviceFeatures2
    {
        internal uint sType;
        internal void* pNext;
        internal fixed uint features[55];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPhysicalDeviceProperties2
    {
        internal uint sType;
        internal void* pNext;
        internal fixed byte properties[1024];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPhysicalDeviceDescriptorIndexingProperties
    {
        internal uint sType;
        internal void* pNext;
        internal uint maxUpdateAfterBindDescriptorsInAllPools;
        internal uint shaderUniformBufferArrayNonUniformIndexingNative;
        internal uint shaderSampledImageArrayNonUniformIndexingNative;
        internal uint shaderStorageBufferArrayNonUniformIndexingNative;
        internal uint shaderStorageImageArrayNonUniformIndexingNative;
        internal uint shaderInputAttachmentArrayNonUniformIndexingNative;
        internal uint robustBufferAccessUpdateAfterBind;
        internal uint quadDivergentImplicitLod;
        internal uint maxPerStageDescriptorUpdateAfterBindSamplers;
        internal uint maxPerStageDescriptorUpdateAfterBindUniformBuffers;
        internal uint maxPerStageDescriptorUpdateAfterBindStorageBuffers;
        internal uint maxPerStageDescriptorUpdateAfterBindSampledImages;
        internal uint maxPerStageDescriptorUpdateAfterBindStorageImages;
        internal uint maxPerStageDescriptorUpdateAfterBindInputAttachments;
        internal uint maxPerStageUpdateAfterBindResources;
        internal uint maxDescriptorSetUpdateAfterBindSamplers;
        internal uint maxDescriptorSetUpdateAfterBindUniformBuffers;
        internal uint maxDescriptorSetUpdateAfterBindUniformBuffersDynamic;
        internal uint maxDescriptorSetUpdateAfterBindStorageBuffers;
        internal uint maxDescriptorSetUpdateAfterBindStorageBuffersDynamic;
        internal uint maxDescriptorSetUpdateAfterBindSampledImages;
        internal uint maxDescriptorSetUpdateAfterBindStorageImages;
        internal uint maxDescriptorSetUpdateAfterBindInputAttachments;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkDeviceCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal uint queueCreateInfoCount;
        internal VkDeviceQueueCreateInfo* pQueueCreateInfos;
        internal uint enabledLayerCount;
        internal byte** ppEnabledLayerNames;
        internal uint enabledExtensionCount;
        internal byte** ppEnabledExtensionNames;
        internal void* pEnabledFeatures;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkDebugUtilsMessengerCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal uint messageSeverity;
        internal uint messageType;
        internal delegate* unmanaged[Cdecl]<uint, uint, VkDebugUtilsMessengerCallbackData*, void*, uint> pfnUserCallback;
        internal void* pUserData;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkDebugUtilsMessengerCallbackData
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal byte* pMessageIdName;
        internal int messageIdNumber;
        internal byte* pMessage;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkQueueFamilyProperties
    {
        internal uint queueFlags;
        internal uint queueCount;
        internal uint timestampValidBits;
        internal uint minImageTransferGranularityWidth;
        internal uint minImageTransferGranularityHeight;
        internal uint minImageTransferGranularityDepth;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkLayerProperties
    {
        internal fixed byte layerName[256];
        internal uint specVersion;
        internal uint implementationVersion;
        internal fixed byte description[256];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkExtensionProperties
    {
        internal fixed byte extensionName[256];
        internal uint specVersion;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkMemoryType
    {
        internal uint PropertyFlags;
        internal uint HeapIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPhysicalDeviceMemoryProperties
    {
        internal uint MemoryTypeCount;
        internal fixed byte MemoryTypesData[256];
        internal uint MemoryHeapCount;
        internal fixed byte MemoryHeapsData[256];

        internal uint GetMemoryTypeFlags(int index)
        {
            fixed (byte* pointer = MemoryTypesData)
            {
                return ((VkMemoryType*)pointer)[index].PropertyFlags;
            }
        }

        internal ulong GetHeapSize(uint type)
        {
            fixed (byte* types = MemoryTypesData, heaps = MemoryHeapsData)
            {
                uint index = ((VkMemoryType*)types)[type].HeapIndex;
                // VkMemoryHeap is a VkDeviceSize followed by flags and alignment padding.
                return *(ulong*)(heaps + index * 16);
            }
        }

        internal uint GetHeapFlags(uint index)
        {
            fixed (byte* heaps = MemoryHeapsData)
            {
                return *(uint*)(heaps + index * 16 + sizeof(ulong));
            }
        }

        internal ulong GetDeviceLocalHeapBytes()
        {
            ulong total = 0;
            for (uint heapIndex = 0; heapIndex < MemoryHeapCount; heapIndex++)
            {
                if ((GetHeapFlags(heapIndex) & MemoryDeviceLocal) != 0)
                {
                    total = ulong.MaxValue - total < GetHeapSizeForIndex(heapIndex)
                        ? ulong.MaxValue
                        : total + GetHeapSizeForIndex(heapIndex);
                }
            }
            return total;
        }

        private ulong GetHeapSizeForIndex(uint index)
        {
            fixed (byte* heaps = MemoryHeapsData)
            {
                return *(ulong*)(heaps + index * 16);
            }
        }

        internal uint GetMemoryTypeHeapIndex(uint index)
        {
            fixed (byte* types = MemoryTypesData)
            {
                return ((VkMemoryType*)types)[index].HeapIndex;
            }
        }

        internal RhiMemoryTopology GetMemoryTopology()
        {
            bool hasDeviceLocalHeap = false;
            bool hasSeparateHostHeap = false;
            for (uint heapIndex = 0; heapIndex < MemoryHeapCount; heapIndex++)
            {
                bool hostVisible = false;
                for (uint typeIndex = 0; typeIndex < MemoryTypeCount; typeIndex++)
                {
                    if (GetMemoryTypeHeapIndex(typeIndex) == heapIndex
                        && (GetMemoryTypeFlags((int)typeIndex) & MemoryHostVisible) != 0)
                    {
                        hostVisible = true;
                        break;
                    }
                }

                if ((GetHeapFlags(heapIndex) & MemoryDeviceLocal) == 0)
                {
                    hasSeparateHostHeap |= hostVisible;
                    continue;
                }

                hasDeviceLocalHeap = true;
                if (!hostVisible)
                {
                    return RhiMemoryTopology.Discrete;
                }
            }

            // A CPU-visible BAR on a discrete adapter does not make system RAM device-local.
            if (!hasDeviceLocalHeap)
            {
                return RhiMemoryTopology.Unknown;
            }
            return hasSeparateHostHeap ? RhiMemoryTopology.Discrete : RhiMemoryTopology.Unified;
        }
    }

    // VkBufferMemoryRequirementsInfo2 and VkImageMemoryRequirementsInfo2 share this layout.
    [StructLayout(LayoutKind.Sequential)]
    internal struct VkResourceMemoryRequirementsInfo2
    {
        internal uint sType;
        internal void* pNext;
        internal ulong resource;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkMemoryRequirements2
    {
        internal uint sType;
        internal void* pNext;
        internal VkMemoryRequirements memoryRequirements;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkMemoryDedicatedRequirements
    {
        internal uint sType;
        internal void* pNext;
        internal uint prefersDedicatedAllocation;
        internal uint requiresDedicatedAllocation;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkMemoryDedicatedAllocateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal ulong image;
        internal ulong buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkMemoryRequirements
    {
        internal ulong size;
        internal ulong alignment;
        internal uint memoryTypeBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkCommandPoolCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal uint queueFamilyIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkCommandBufferAllocateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal ulong commandPool;
        internal uint level;
        internal uint commandBufferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkCommandBufferBeginInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal void* pInheritanceInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkFenceCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkSubmitInfo2
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal uint waitSemaphoreInfoCount;
        internal VkSemaphoreSubmitInfo* pWaitSemaphoreInfos;
        internal uint commandBufferInfoCount;
        internal VkCommandBufferSubmitInfo* pCommandBufferInfos;
        internal uint signalSemaphoreInfoCount;
        internal VkSemaphoreSubmitInfo* pSignalSemaphoreInfos;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkSemaphoreSubmitInfo
    {
        internal uint sType;
        internal void* pNext;
        internal ulong semaphore;
        internal ulong value;
        internal ulong stageMask;
        internal uint deviceIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkCommandBufferSubmitInfo
    {
        internal uint sType;
        internal void* pNext;
        internal nint commandBuffer;
        internal uint deviceMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkSemaphoreCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkBufferCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal ulong size;
        internal uint usage;
        internal uint sharingMode;
        internal uint queueFamilyIndexCount;
        internal uint* pQueueFamilyIndices;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkMemoryAllocateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal ulong allocationSize;
        internal uint memoryTypeIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkMappedMemoryRange
    {
        internal uint sType;
        internal void* pNext;
        internal ulong memory;
        internal ulong offset;
        internal ulong size;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkImageCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal uint imageType;
        internal uint format;
        internal uint extentWidth;
        internal uint extentHeight;
        internal uint extentDepth;
        internal uint mipLevels;
        internal uint arrayLayers;
        internal uint samples;
        internal uint tiling;
        internal uint usage;
        internal uint sharingMode;
        internal uint queueFamilyIndexCount;
        internal uint* pQueueFamilyIndices;
        internal uint initialLayout;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkImageFormatProperties
    {
        internal uint maxExtentWidth;
        internal uint maxExtentHeight;
        internal uint maxExtentDepth;
        internal uint maxMipLevels;
        internal uint maxArrayLayers;
        internal uint sampleCounts;
        internal ulong maxResourceSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkImageViewCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal ulong image;
        internal uint viewType;
        internal uint format;
        internal uint componentR;
        internal uint componentG;
        internal uint componentB;
        internal uint componentA;
        internal VkImageSubresourceRange subresourceRange;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkImageSubresourceRange
    {
        internal uint aspectMask;
        internal uint baseMipLevel;
        internal uint levelCount;
        internal uint baseArrayLayer;
        internal uint layerCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkImageMemoryBarrier2
    {
        internal uint sType;
        internal void* pNext;
        internal ulong srcStageMask;
        internal ulong srcAccessMask;
        internal ulong dstStageMask;
        internal ulong dstAccessMask;
        internal uint oldLayout;
        internal uint newLayout;
        internal uint srcQueueFamilyIndex;
        internal uint dstQueueFamilyIndex;
        internal ulong image;
        internal VkImageSubresourceRange subresourceRange;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkBufferMemoryBarrier2
    {
        internal uint sType;
        internal void* pNext;
        internal ulong srcStageMask;
        internal ulong srcAccessMask;
        internal ulong dstStageMask;
        internal ulong dstAccessMask;
        internal uint srcQueueFamilyIndex;
        internal uint dstQueueFamilyIndex;
        internal ulong buffer;
        internal ulong offset;
        internal ulong size;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkMemoryBarrier2
    {
        internal uint sType;
        internal void* pNext;
        internal ulong srcStageMask;
        internal ulong srcAccessMask;
        internal ulong dstStageMask;
        internal ulong dstAccessMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkDependencyInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint dependencyFlags;
        internal uint memoryBarrierCount;
        internal void* pMemoryBarriers;
        internal uint bufferMemoryBarrierCount;
        internal void* pBufferMemoryBarriers;
        internal uint imageMemoryBarrierCount;
        internal VkImageMemoryBarrier2* pImageMemoryBarriers;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkRenderingAttachmentInfo
    {
        internal uint sType;
        internal void* pNext;
        internal ulong imageView;
        internal uint imageLayout;
        internal uint resolveMode;
        internal ulong resolveImageView;
        internal uint resolveImageLayout;
        internal uint loadOp;
        internal uint storeOp;
        internal fixed float clearValue[4];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkRenderingInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal VkRect2D renderArea;
        internal uint layerCount;
        internal uint viewMask;
        internal uint colorAttachmentCount;
        internal VkRenderingAttachmentInfo* pColorAttachments;
        internal VkRenderingAttachmentInfo* pDepthAttachment;
        internal VkRenderingAttachmentInfo* pStencilAttachment;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkShaderModuleCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal nuint codeSize;
        internal uint* pCode;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkDescriptorSetLayoutBinding
    {
        internal uint binding;
        internal uint descriptorType;
        internal uint descriptorCount;
        internal uint stageFlags;
        internal ulong* pImmutableSamplers;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkDescriptorSetLayoutCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal uint bindingCount;
        internal VkDescriptorSetLayoutBinding* pBindings;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkDescriptorSetLayoutBindingFlagsCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint bindingCount;
        internal uint* pBindingFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPipelineLayoutCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal uint setLayoutCount;
        internal ulong* pSetLayouts;
        internal uint pushConstantRangeCount;
        internal void* pPushConstantRanges;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPushConstantRange
    {
        internal uint stageFlags;
        internal uint offset;
        internal uint size;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkDescriptorPoolSize
    {
        internal uint type;
        internal uint descriptorCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkDescriptorPoolCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal uint maxSets;
        internal uint poolSizeCount;
        internal VkDescriptorPoolSize* pPoolSizes;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkDescriptorSetAllocateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal ulong descriptorPool;
        internal uint descriptorSetCount;
        internal ulong* pSetLayouts;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkDescriptorBufferInfo
    {
        internal ulong buffer;
        internal ulong offset;
        internal ulong range;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkDescriptorImageInfo
    {
        internal ulong sampler;
        internal ulong imageView;
        internal uint imageLayout;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkWriteDescriptorSet
    {
        internal uint sType;
        internal void* pNext;
        internal ulong dstSet;
        internal uint dstBinding;
        internal uint dstArrayElement;
        internal uint descriptorCount;
        internal uint descriptorType;
        internal void* pImageInfo;
        internal VkDescriptorBufferInfo* pBufferInfo;
        internal void* pTexelBufferView;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPipelineShaderStageCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal uint stage;
        internal ulong module;
        internal byte* pName;
        internal void* pSpecializationInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkVertexInputBindingDescription
    {
        internal uint binding;
        internal uint stride;
        internal uint inputRate;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkVertexInputAttributeDescription
    {
        internal uint location;
        internal uint binding;
        internal uint format;
        internal uint offset;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPipelineVertexInputStateCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal uint vertexBindingDescriptionCount;
        internal VkVertexInputBindingDescription* pVertexBindingDescriptions;
        internal uint vertexAttributeDescriptionCount;
        internal VkVertexInputAttributeDescription* pVertexAttributeDescriptions;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPipelineInputAssemblyStateCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal uint topology;
        internal uint primitiveRestartEnable;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkViewport
    {
        internal float x;
        internal float y;
        internal float width;
        internal float height;
        internal float minDepth;
        internal float maxDepth;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkOffset2D
    {
        internal int x;
        internal int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkExtent2D
    {
        internal uint width;
        internal uint height;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkRect2D
    {
        internal VkOffset2D offset;
        internal VkExtent2D extent;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPipelineViewportStateCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal uint viewportCount;
        internal VkViewport* pViewports;
        internal uint scissorCount;
        internal VkRect2D* pScissors;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPipelineRasterizationStateCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal uint depthClampEnable;
        internal uint rasterizerDiscardEnable;
        internal uint polygonMode;
        internal uint cullMode;
        internal uint frontFace;
        internal uint depthBiasEnable;
        internal float depthBiasConstantFactor;
        internal float depthBiasClamp;
        internal float depthBiasSlopeFactor;
        internal float lineWidth;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPipelineMultisampleStateCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal uint rasterizationSamples;
        internal uint sampleShadingEnable;
        internal float minSampleShading;
        internal void* pSampleMask;
        internal uint alphaToCoverageEnable;
        internal uint alphaToOneEnable;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPipelineColorBlendAttachmentState
    {
        internal uint blendEnable;
        internal uint srcColorBlendFactor;
        internal uint dstColorBlendFactor;
        internal uint colorBlendOp;
        internal uint srcAlphaBlendFactor;
        internal uint dstAlphaBlendFactor;
        internal uint alphaBlendOp;
        internal uint colorWriteMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPipelineColorBlendStateCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal uint logicOpEnable;
        internal uint logicOp;
        internal uint attachmentCount;
        internal VkPipelineColorBlendAttachmentState* pAttachments;
        internal fixed float blendConstants[4];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPipelineDynamicStateCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal uint dynamicStateCount;
        internal uint* pDynamicStates;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPipelineDepthStencilStateCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal uint depthTestEnable;
        internal uint depthWriteEnable;
        internal uint depthCompareOp;
        internal uint depthBoundsTestEnable;
        internal uint stencilTestEnable;
        internal VkStencilOpState front;
        internal VkStencilOpState back;
        internal float minDepthBounds;
        internal float maxDepthBounds;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkStencilOpState
    {
        internal uint failOp;
        internal uint passOp;
        internal uint depthFailOp;
        internal uint compareOp;
        internal uint compareMask;
        internal uint writeMask;
        internal uint reference;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkPipelineRenderingCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint viewMask;
        internal uint colorAttachmentCount;
        internal uint* pColorAttachmentFormats;
        internal uint depthAttachmentFormat;
        internal uint stencilAttachmentFormat;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkGraphicsPipelineCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal uint stageCount;
        internal VkPipelineShaderStageCreateInfo* pStages;
        internal VkPipelineVertexInputStateCreateInfo* pVertexInputState;
        internal VkPipelineInputAssemblyStateCreateInfo* pInputAssemblyState;
        internal void* pTessellationState;
        internal VkPipelineViewportStateCreateInfo* pViewportState;
        internal VkPipelineRasterizationStateCreateInfo* pRasterizationState;
        internal VkPipelineMultisampleStateCreateInfo* pMultisampleState;
        internal VkPipelineDepthStencilStateCreateInfo* pDepthStencilState;
        internal VkPipelineColorBlendStateCreateInfo* pColorBlendState;
        internal VkPipelineDynamicStateCreateInfo* pDynamicState;
        internal ulong layout;
        internal ulong renderPass;
        internal uint subpass;
        internal ulong basePipelineHandle;
        internal int basePipelineIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkComputePipelineCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal VkPipelineShaderStageCreateInfo stage;
        internal ulong layout;
        internal ulong basePipelineHandle;
        internal int basePipelineIndex;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkSamplerCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal uint magFilter;
        internal uint minFilter;
        internal uint mipmapMode;
        internal uint addressModeU;
        internal uint addressModeV;
        internal uint addressModeW;
        internal float mipLodBias;
        internal uint anisotropyEnable;
        internal float maxAnisotropy;
        internal uint compareEnable;
        internal uint compareOp;
        internal float minLod;
        internal float maxLod;
        internal uint borderColor;
        internal uint unnormalizedCoordinates;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkQueryPoolCreateInfo
    {
        internal uint sType;
        internal void* pNext;
        internal uint flags;
        internal uint queryType;
        internal uint queryCount;
        internal uint pipelineStatistics;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal struct VkClearColorValue
    {
        [FieldOffset(0)]
        internal fixed float float32[4];
        [FieldOffset(0)]
        internal fixed uint uint32[4];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkClearAttachment
    {
        internal uint aspectMask;
        internal uint colorAttachment;
        internal VkClearColorValue clearValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkClearRect
    {
        internal VkRect2D rect;
        internal uint baseArrayLayer;
        internal uint layerCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkBufferImageCopy
    {
        internal ulong bufferOffset;
        internal uint bufferRowLength;
        internal uint bufferImageHeight;
        internal uint aspectMask;
        internal uint mipLevel;
        internal uint baseArrayLayer;
        internal uint layerCount;
        internal int imageOffsetX;
        internal int imageOffsetY;
        internal int imageOffsetZ;
        internal uint imageExtentWidth;
        internal uint imageExtentHeight;
        internal uint imageExtentDepth;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkOffset3D
    {
        internal int x;
        internal int y;
        internal int z;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkExtent3D
    {
        internal uint width;
        internal uint height;
        internal uint depth;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkImageSubresourceLayers
    {
        internal uint aspectMask;
        internal uint mipLevel;
        internal uint baseArrayLayer;
        internal uint layerCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkImageCopy
    {
        internal VkImageSubresourceLayers srcSubresource;
        internal VkOffset3D srcOffset;
        internal VkImageSubresourceLayers dstSubresource;
        internal VkOffset3D dstOffset;
        internal VkExtent3D extent;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkImageResolve
    {
        internal VkImageSubresourceLayers srcSubresource;
        internal VkOffset3D srcOffset;
        internal VkImageSubresourceLayers dstSubresource;
        internal VkOffset3D dstOffset;
        internal VkExtent3D extent;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkImageBlit
    {
        internal VkImageSubresourceLayers srcSubresource;
        internal fixed int srcOffsets[6];
        internal VkImageSubresourceLayers dstSubresource;
        internal fixed int dstOffsets[6];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct VkBufferCopy
    {
        internal ulong srcOffset;
        internal ulong dstOffset;
        internal ulong size;
    }
}
