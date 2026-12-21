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

    [Fact]
    public void BrowserTransport_RejectsMalformedJsonShapesAndNonStringTextValues()
    {
        const string stableId = "c1744102-d842-4f94-9cf0-e7415fb0a012";
        const string validAction =
            """{"treeVersion":"9007199254740993","stableId":"c1744102-d842-4f94-9cf0-e7415fb0a012","action":1,"value":"open"}""";
        Assert.True(WebPlatformAccessibilityTransport.TryParseActionRequest(
            validAction,
            out AccessibilityActionRequest action));
        Assert.Equal(9_007_199_254_740_993UL, action.TreeVersion);
        Assert.Equal(stableId, action.StableId.ToString());
        Assert.Equal("open", action.Value);

        Assert.False(WebPlatformAccessibilityTransport.TryParseActionRequest("[]", out _));
        Assert.False(WebPlatformAccessibilityTransport.TryParseActionRequest(null!, out _));
        Assert.False(WebPlatformAccessibilityTransport.TryParseActionRequest(
            """{"treeVersion":1,"stableId":"c1744102-d842-4f94-9cf0-e7415fb0a012","action":1}""",
            out _));
        Assert.False(WebPlatformAccessibilityTransport.TryParseActionRequest(
            """{"treeVersion":"1","stableId":"c1744102-d842-4f94-9cf0-e7415fb0a012","action":1,"value":[]}""",
            out _));

        const string validTextEdit =
            """{"treeVersion":"7","stableId":"c1744102-d842-4f94-9cf0-e7415fb0a012","text":"A😀B","selectionStart":3,"selectionLength":0,"compositionText":"","compositionStart":0,"compositionLength":0,"kind":0}""";
        Assert.True(WebPlatformAccessibilityTransport.TryParseTextEditEvent(
            validTextEdit,
            out AccessibilityTextEditEvent edit));
        Assert.Equal("A😀B", edit.Text);
        Assert.Equal(3, edit.SelectionStart);
        Assert.False(WebPlatformAccessibilityTransport.TryParseTextEditEvent("null", out _));
        Assert.False(WebPlatformAccessibilityTransport.TryParseTextEditEvent(null!, out _));
        Assert.False(WebPlatformAccessibilityTransport.TryParseTextEditEvent(
            """{"treeVersion":"7","stableId":"c1744102-d842-4f94-9cf0-e7415fb0a012","text":{},"selectionStart":0,"selectionLength":0,"compositionText":"","compositionStart":0,"compositionLength":0,"kind":0}""",
            out _));
        Assert.False(WebPlatformAccessibilityTransport.TryParseTextEditEvent(
            """{"treeVersion":"7","stableId":"c1744102-d842-4f94-9cf0-e7415fb0a012","text":"x","selectionStart":"0","selectionLength":0,"compositionText":"","compositionStart":0,"compositionLength":0,"kind":0}""",
            out _));
    }
}
