using Aibou.Rendering.RenderGraph;
using Aibou.Rhi;
using Xunit;

namespace Aibou.UnitTests;

public sealed class RenderGraphCaptureTests
{
    [Fact]
    public void CaptureDiagnostics_FlagSlowPassesAndUnusedTransientsWithNextSteps()
    {
        RenderGraphCapture capture = CreateCapture(
            passName: "ExpensivePass",
            cpuMs: 12,
            gpuMs: 10,
            resourceName: "ColorTarget");

        Assert.Contains(capture.Diagnostics, diagnostic => diagnostic.Code == "RG001" &&
            diagnostic.Message.Contains("UnusedScratch", StringComparison.Ordinal) &&
            diagnostic.Recommendation.Contains("connect the texture", StringComparison.Ordinal));
        Assert.Contains(capture.Diagnostics, diagnostic => diagnostic.Code == "RG002" &&
            diagnostic.PassName == "ExpensivePass");
        Assert.Contains(capture.Diagnostics, diagnostic => diagnostic.Code == "RG003" &&
            diagnostic.PassName == "ExpensivePass");
        Assert.DoesNotContain(capture.Diagnostics, diagnostic => diagnostic.Code == "RG004");
    }

    [Fact]
    public void HtmlReport_ProvidesAccessibleTimelinesAndEscapesGraphNames()
    {
        RenderGraphCapture capture = CreateCapture(
            passName: "<script>alert(1)</script>",
            cpuMs: 1,
            gpuMs: 1,
            resourceName: "Color & Depth");

        string report = capture.ToHtml();

        Assert.Contains("role=\"img\"", report);
        Assert.Contains("<caption>", report);
        Assert.Contains("Resource lifetimes", report);
        Assert.Contains("Resource lifetime timeline", report);
        Assert.Contains("Pass/resource edges", report);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", report);
        Assert.DoesNotContain("<script>alert(1)</script>", report);
        Assert.Contains("Color &amp; Depth", report);
    }

    private static RenderGraphCapture CreateCapture(string passName, double cpuMs, double gpuMs, string resourceName)
    {
        var description = new RhiTextureDesc(
            16, 8, RhiFormat.R8G8B8A8_UNorm,
            RhiTextureUsage.RenderTarget | RhiTextureUsage.ShaderResource);
        var pass = new RenderGraphPassCapture(
            0, passName, -1, RenderPassStage.Geometry, 0, RenderPassScope.PerView,
            RhiQueueType.Graphics, 0, cpuMs, 0, gpuMs);
        var resource = new RenderGraphResourceCapture(
            0, resourceName, -1, description, 0, 0, 1, 512, false, false, false);
        var unused = new RenderGraphResourceCapture(
            1, "UnusedScratch", -1, description, -1, -1, 2, 512, false, false, false);
        var usage = new RenderGraphUsageCapture(
            0, passName, -1, 0, resourceName, RhiResourceState.RenderTarget);
        return new RenderGraphCapture(
            "Test backend",
            42,
            DateTimeOffset.UnixEpoch,
            16.6,
            12.3,
            8,
            8,
            new RenderGraphCost(1, 2, 1, 0, 1),
            new RenderGraphTransientMemory(1024, 512, 1024, 2),
            [pass],
            [resource, unused],
            [usage],
            []);
    }
}
