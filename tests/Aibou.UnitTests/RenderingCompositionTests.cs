using System.Numerics;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Rendering.RenderGraph;
using Aibou.Rhi.WebGpu;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class RenderingCompositionTests
{
    [Fact]
    public void RenderPassRecipe_InsertsReplacesAndRemovesByName()
    {
        using var recipe = new RenderPassRecipe();
        recipe.Add(new ProbePass("A"));
        recipe.Add(new ProbePass("B"));

        Assert.True(recipe.InsertBefore("B", new ProbePass("BeforeB")));
        Assert.True(recipe.Replace("A", new ProbePass("ReplacedA")));
        Assert.True(recipe.Remove("B"));
        Assert.Equal(["ReplacedA", "BeforeB"], recipe.Passes.Select(static p => p.Name));
    }

    [Fact]
    public void RendererOptions_ValidateRejectsInvalidDimensionsAndUploadCapacity()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RendererOptions { Width = 0 }.Validate());
        Assert.Throws<ArgumentException>(() => new RendererOptions { InternalWidth = 100 }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new RendererOptions { MaxContentUploadsPerFrame = -1 }.Validate());
    }

    [Fact]
    public void GeometryDecomposition_ProducesCornersAndFrustumCulls()
    {
        var decomposition = new GeometryDecomposition(new BoundingBox(new Vector3(-1), new Vector3(1)));
        Span<Vector3> corners = stackalloc Vector3[8];
        decomposition.GetCorners(corners);
        Assert.Equal(new Vector3(-1), corners[0]);
        Assert.Equal(new Vector3(1), corners[7]);

        CameraState camera = CameraState.CreateDefault();
        camera.UpdateMatrices(0, false);
        Assert.True(decomposition.Intersects(RenderView.FromCamera(camera)));
    }

    [Fact]
    public void RenderGraphCost_ReportsBareFloor()
    {
        var cost = new RenderGraphCost(0, 0, 0, 0, 0);
        Assert.True(cost.IsBare);
    }

    [Fact]
    public void BareRendererConstruction_StaysBelowEightMiBOfManagedAllocation()
    {
        using var device = new WebGpuRhiDevice(new WebGpuRhiOptions
        {
            InitialWidth = 32,
            InitialHeight = 32,
            Bridge = new NullWebGpuBridge()
        });
        var options = new RendererOptions { UseDefault3DPasses = false };
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long before = GC.GetAllocatedBytesForCurrentThread();
        using (var renderer = new RendererSubsystem(options, device))
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.True(allocated < 8L * 1024 * 1024,
                $"Bare renderer construction allocated {allocated / (1024d * 1024d):F2} MiB.");
            Assert.Equal(0, renderer.UniqueSkinnedPalettesLastFrame);
            Assert.Equal(0, renderer.RenderGraphPassesCount);
        }
    }

    private sealed class ProbePass(string name) : IRenderPass
    {
        public string Name { get; } = name;
        public RenderPassStage Stage => RenderPassStage.Geometry;
        public void Setup(RenderGraphBuilder builder) { }
        public void Execute(RenderGraphContext context) { }
    }
}
