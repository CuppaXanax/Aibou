using Aibou.Rhi;
using Aibou.Rhi.Vulkan;
using Xunit;

namespace Aibou.IntegrationTests;

public sealed class VulkanMemoryAllocatorTests
{
    [Fact]
    public static unsafe void DeviceDiscoveryConsidersGraphicsQueuesBeyondFirst64Families()
    {
        Assert.Equal((64u, 48u), VulkanRhiDevice.FindGraphicsQueue(0, &EnumerateFamilies));
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly]
    private static unsafe void EnumerateFamilies(nint device, uint* count, VulkanNative.VkQueueFamilyProperties* families)
    {
        const uint available = 65;
        *count = families == null ? available : Math.Min(*count, available);
        if (families != null)
        {
            for (uint i = 0; i < *count; i++)
            {
                families[i] = new VulkanNative.VkQueueFamilyProperties
                {
                    queueCount = 1,
                    timestampValidBits = i == available - 1 ? 48u : 0u,
                    queueFlags = i == available - 1 ? VulkanNative.QueueGraphics | VulkanNative.QueueCompute : 0
                };
            }
        }
    }

    [Fact]
    public void ReusesAlignmentGapsAndCoalescesWithoutFreeingLiveNeighbors()
    {
        Backend backend = new();
        VulkanMemoryAllocator allocator = new(backend, 256, 1, 1);
        var a = allocator.Allocate(33, 1, 0, VulkanMemoryKind.Buffer);
        var b = allocator.Allocate(64, 128, 0, VulkanMemoryKind.Buffer);
        var c = allocator.Allocate(64, 32, 0, VulkanMemoryKind.Buffer);
        Assert.Equal(128UL, b.Offset);
        Assert.Equal(64UL, c.Offset);
        Assert.Single(backend.Requests);
        a.Dispose();
        c.Dispose();
        var replacement = allocator.Allocate(128, 1, 0, VulkanMemoryKind.Buffer);
        Assert.Equal(0UL, replacement.Offset);
        a.Dispose();
        b.Dispose();
        Assert.Empty(backend.Freed);
        replacement.Dispose();
        Assert.Equal(replacement.Memory, Assert.Single(backend.Freed));
    }

    [Fact]
    public void SeparatesTypesOptimalImagesAndMappedBuffersAndPadsCacheRanges()
    {
        Backend backend = new();
        VulkanMemoryAllocator allocator = new(backend, 1024, 64, 4);
        using var buffer = allocator.Allocate(8, 4, 0, VulkanMemoryKind.Buffer);
        using var other = allocator.Allocate(8, 4, 1, VulkanMemoryKind.Buffer);
        using var image = allocator.Allocate(8, 4, 0, VulkanMemoryKind.Image);
        using var secondImage = allocator.Allocate(8, 4, 0, VulkanMemoryKind.Image);
        using var a = allocator.Allocate(65, 4, 0, VulkanMemoryKind.MappedBuffer);
        using var b = allocator.Allocate(1, 4, 0, VulkanMemoryKind.MappedBuffer);
        Assert.Equal(4, backend.Requests.Count);
        Assert.Equal(image.Memory, secondImage.Memory);
        Assert.NotEqual(image.Offset, secondImage.Offset);
        Assert.Equal(a.Memory, b.Memory);
        Assert.Equal(128UL, a.Size);
        Assert.Equal(128UL, b.Offset);
        Assert.Equal(64UL, b.Size);
        Assert.Equal(a.Mapped + 128, b.Mapped);
        Assert.Equal((nint)0, secondImage.Mapped);
    }

    [Fact]
    public void DedicatedAndOversizedAllocationsUseExactSizeAndRespectBlockLimit()
    {
        Backend backend = new();
        VulkanMemoryAllocator allocator = new(backend, 256, 64, 2);
        using var ordinary = allocator.Allocate(8, 8, 2, VulkanMemoryKind.MappedBuffer);
        var dedicated = allocator.Allocate(97, 8, 2, VulkanMemoryKind.MappedBuffer, dedicatedResource: 42);
        Assert.Equal((97UL, 2u, VulkanMemoryKind.MappedBuffer, 42UL), backend.Requests[1]);
        Assert.Equal(0UL, dedicated.Offset);
        Assert.Throws<InvalidOperationException>(() => allocator.Allocate(257, 1, 0, VulkanMemoryKind.Image));
        Assert.Equal(2, backend.Requests.Count);
        dedicated.Dispose();
        using var oversized = allocator.Allocate(257, 1, 0, VulkanMemoryKind.Image);
        Assert.Equal(257UL, backend.Requests[^1].Size);
    }

    [Fact]
    public void FailedBlockCreationDoesNotConsumeBudget()
    {
        Backend backend = new() { Fail = true };
        VulkanMemoryAllocator allocator = new(backend, 128, 1, 1);
        Assert.Throws<InvalidOperationException>(() => allocator.Allocate(32, 1, 0, VulkanMemoryKind.Buffer));
        backend.Fail = false;
        using var live = allocator.Allocate(32, 1, 0, VulkanMemoryKind.Buffer);
        Assert.Equal(0UL, live.Offset);
        Assert.Empty(backend.Freed);
    }

    [Fact]
    [Trait(TestCategory.Name, TestCategory.Gpu)]
    public void MappedUploadsRemainIndependentAcrossSiblingDestruction()
    {
        const string requireValidationVariable = "AIBOU_REQUIRE_VULKAN_VALIDATION";
        bool requireValidation = Environment.GetEnvironmentVariable(requireValidationVariable) == "1";
        if (!requireValidation && !VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }

        using VulkanRhiDevice device = new(new VulkanRhiOptions { EnableValidation = true, RequireValidation = requireValidation });
        RhiBufferDesc desc = new(256, RhiBufferUsage.CopySrc, RhiHeapType.Upload);
        var a = device.CreateBuffer(desc);
        var b = device.CreateBuffer(desc);
        device.UploadBufferData<byte>(b, [1, 2, 3, 4]);
        device.UploadBufferData<byte>(a, [5, 6, 7, 8]);
        device.DestroyBuffer(a);
        byte[] result = new byte[4];
        Assert.True(device.TryReadbackBuffer(b, result));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, result);
        device.DestroyBuffer(b);
        device.WaitIdle();
        Assert.Equal(0, device.ValidationErrorCount);
    }

    [Fact]
    [Trait(TestCategory.Name, TestCategory.Gpu)]
    public void UploadBurstPreservesCopiesAcrossStagingPages()
    {
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            return;
        }

        using VulkanRhiDevice device = new(new VulkanRhiOptions { EnableValidation = true });
        const int ringSize = 16 * 1024 * 1024;
        var buffer = device.CreateBuffer(new RhiBufferDesc(ringSize + 4, RhiBufferUsage.CopyDst, RhiHeapType.Default));
        var bytes = new byte[ringSize];
        bytes[0] = 17;
        device.UploadBufferData<byte>(buffer, bytes);
        device.BeginFrame();
        device.UploadBufferData<byte>(buffer, [21, 22, 23, 24], ringSize);
        device.EndFrame();
        device.WaitIdle();
        byte[] result = new byte[4];
        Assert.True(device.TryReadbackBuffer(buffer, result));
        Assert.Equal(17, result[0]);
        Assert.True(device.TryReadbackBuffer(buffer, result, ringSize));
        Assert.Equal(new byte[] { 21, 22, 23, 24 }, result);
        device.DestroyBuffer(buffer);
        Assert.Equal(0, device.ValidationErrorCount);
    }

    private sealed class Backend : IVulkanMemoryBackend
    {
        internal List<(ulong Size, uint Type, VulkanMemoryKind Kind, ulong Dedicated)> Requests { get; } = [];
        internal List<ulong> Freed { get; } = [];
        internal bool Fail { get; set; }

        public (ulong Memory, nint Mapped) Allocate(ulong size, uint type, VulkanMemoryKind kind, ulong dedicatedResource)
        {
            if (Fail)
            {
                throw new InvalidOperationException();
            }

            Requests.Add((size, type, kind, dedicatedResource));
            return ((ulong)Requests.Count, kind == VulkanMemoryKind.MappedBuffer ? 4096 : 0);
        }

        public void Free(ulong memory, nint mapped) => Freed.Add(memory);
    }
}
