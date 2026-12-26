using Aibou.Rhi.Vulkan;
using Xunit;

namespace Aibou.UnitTests;

public sealed class VulkanSubmissionTraceTests
{
    [Fact]
    public void OutstandingFenceWaitIsReadableBeforeDeviceShutdown()
    {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            using var trace = new VulkanSubmissionTrace(directory);
            string file = Assert.Single(Directory.GetFiles(directory));
            trace.Write(8, 1, "recorded-scope", 3, detail: "MainGeometryPass");
            trace.Write(8, 1, "vkQueueSubmit2", 3, 17, 18, 19);
            trace.Write(8, 1, "submit-return", 3, 17);
            trace.Write(11, 1, "frame-wait", fence: 17);
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            string[] lines = reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(4, lines.Length);
            Assert.Contains("MainGeometryPass", lines[0]);
            Assert.Contains("queue=3 fence=11 wait=12 signal=13", lines[1]);
            Assert.Contains("submit-return", lines[2]);
            Assert.Contains("frame=11 slot=1 frame-wait queue=0 fence=11", lines[3]);
            Assert.Throws<TimeoutException>(() => trace.FinishFrameWait(11, 1, 17, 2));
            string timeout = Assert.IsType<string>(reader.ReadLine());
            Assert.Contains("frame=11 slot=1 frame-wait-return queue=0 fence=11", timeout);
            Assert.Contains("result=2", timeout);

            long before = GC.GetAllocatedBytesForCurrentThread();
            trace.Write(12, 2, "vkQueueSubmit2", 3, 17, 18, 19);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0L, allocated);
            Assert.Contains("frame=12 slot=2 vkQueueSubmit2", reader.ReadLine());
        }
        finally
        {
            foreach (string file in Directory.GetFiles(directory))
            {
                File.Delete(file);
            }
            Directory.Delete(directory);
        }
    }
}
