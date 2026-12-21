using Aibou.Core.Hosting;
using Aibou.Platform;
using Aibou.Platform.Web;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class WebAccessibilityTransportTests
{
    [Fact]
    public void WebPlatform_RegistersItsBrowserAccessibilityTransport()
    {
        using IAibouHost host = AibouHostBuilder.Create()
            .UseWebPlatform(canvasElementId: "accessibility-canvas")
            .Build();
        WebPlatformSubsystem subsystem = host.Services.GetRequiredService<WebPlatformSubsystem>();
        IPlatformAccessibilityTransport registered =
            host.Services.GetRequiredService<IPlatformAccessibilityTransport>();

        Assert.Same(subsystem.AccessibilityTransport, registered);
        Assert.Same(registered, host.Services.GetRequiredService<IPlatformAccessibilityTransport>());
        AllocationGate.AssertZeroAllocation(() => _ = subsystem.AccessibilityTransport);
    }

    [Fact]
    public void BrowserTransport_ReportsUnavailableInteropAndLeavesFailedSessionsInactive()
    {
        var transport = new WebPlatformAccessibilityTransport("missing-canvas");
        AccessibilityTreeSnapshot tree = new(1, null);
        Func<AccessibilityActionRequest, bool> actionHandler = static _ => true;
        Func<AccessibilityTextEditEvent, bool> textEditHandler = static _ => true;
        var textInput = new AccessibilityTextInputSnapshot(
            1,
            Guid.NewGuid(),
            "text",
            0,
            0,
            string.Empty,
            0,
            0,
            new AccessibilityRect(0, 0, 1, 16));

        Assert.False(transport.Attach(tree, actionHandler, textEditHandler));
        Assert.False(transport.UpdateTree(tree));
        Assert.False(transport.Announce(new AccessibilityAnnouncement("hello", PlatformAccessibilityPoliteness.Polite)));
        Assert.False(transport.BeginTextInput(textInput));
        Assert.False(transport.UpdateTextInput(textInput));
        transport.EndTextInput(textInput.StableId);
        transport.Detach();

        Assert.False(transport.HandleAction("{}"));
        Assert.False(transport.HandleTextEdit("{}"));
    }
}
