using Aibou.Input;
using Aibou.Surfaces;
using Aibou.UI;
using Aibou.Platform;
using R3;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class UiAccessibilityTests
{
    [Fact]
    public void UiSurfaceHost_PublishesAutomaticSemanticsAndRoutesAccessibilityActions()
    {
        var root = new UiPanel { Width = 240, Height = 120, Id = "root" };
        var label = new UiText("Score: 0") { Height = 20, Id = "score" };
        using var button = new UiButton("Add point") { Width = 120, Height = 32, Id = "add" };
        label.AccessibleActions = UiAccessibilityAction.SetValue;
        root.AddChild(label);
        root.AddChild(button);

        using var host = new UiSurfaceHost(new SurfaceId(501), "semantics", 240, 120, root);
        var bridge = new RecordingAccessibilityBridge();
        host.AccessibilityBridge = bridge;
        host.UpdateAndRender();

        UiSemanticTree tree = host.Semantics;
        Assert.NotNull(tree.Root);
        Assert.Equal(UiAccessibleRole.Panel, tree.Root!.Role);
        Assert.Equal("root", tree.Root.Id);
        Assert.Equal(2, tree.Root.Children.Count);

        UiSemanticsNode labelNode = tree.Root.Children[0];
        Assert.Equal(UiAccessibleRole.Text, labelNode.Role);
        Assert.Equal("Score: 0", labelNode.Label);
        Assert.Equal("score", labelNode.Id);

        UiSemanticsNode buttonNode = tree.Root.Children[1];
        Assert.Equal(UiAccessibleRole.Button, buttonNode.Role);
        Assert.Equal("Add point", buttonNode.Label);
        Assert.Equal(UiAccessibilityAction.Invoke | UiAccessibilityAction.Focus, buttonNode.Actions);

        int clicks = 0;
        using var clickSub = button.Clicked.Subscribe(_ => clicks++);
        Assert.True(host.PerformAccessibilityAction(button, UiAccessibilityAction.Invoke));
        Assert.Equal(1, clicks);
        Assert.True(host.PerformAccessibilityAction(button, UiAccessibilityAction.Focus));
        Assert.Same(button, host.FocusManager.FocusedElement);

        Assert.True(host.PerformAccessibilityAction(label, UiAccessibilityAction.SetValue, "Score: 1"));
        Assert.Equal("Score: 1", host.Semantics.Root!.Children[0].Value);
        Assert.True(bridge.UpdateCount >= 2);
        Assert.True((host.Semantics.Root.Children[1].States & UiAccessibilityState.Focused) != 0);
    }

    [Fact]
    public void UiSurfaceHost_PublishesRoleMetadataIdentityAndOnlyNotifiesBridgeWhenDirty()
    {
        var root = new UiPanel
        {
            Width = 240,
            Height = 120,
            FlexDirection = UiFlexDirection.Column,
            FlowDirection = FlowDirection.RightToLeft
        };
        var heading = new UiText("Settings")
        {
            AccessibleRole = UiAccessibleRole.Heading,
            HeadingLevel = 2,
            Width = 80,
            Height = 20
        };
        var liveRegion = new UiText("Saved")
        {
            AccessibleRole = UiAccessibleRole.LiveRegion,
            LivePoliteness = UiLivePoliteness.Assertive,
            Height = 20
        };
        var link = new UiText("Help")
        {
            AccessibleRole = UiAccessibleRole.Link,
            Width = 60,
            Height = 20
        };
        var readOnlyTextBox = new UiText("fixed")
        {
            AccessibleRole = UiAccessibleRole.TextBox,
            AccessibleActions = UiAccessibilityAction.SetValue,
            AccessibleStates = UiAccessibilityState.ReadOnly,
            Width = 80,
            Height = 20
        };
        var focusable = new UiPanel { Focusable = true, Width = 40, Height = 20 };
        root.AddChild(heading);
        root.AddChild(liveRegion);
        root.AddChild(link);
        root.AddChild(readOnlyTextBox);
        root.AddChild(focusable);

        using var host = new UiSurfaceHost(new SurfaceId(505), "semantics-metadata", 240, 120, root);
        var bridge = new RecordingAccessibilityBridge();
        host.AccessibilityBridge = bridge;
        Assert.Equal(1, bridge.UpdateCount);
        UiSemanticTree initialTree = host.Semantics;
        Assert.Equal(1, bridge.UpdateCount);
        Assert.True(host.UpdateAndRender());
        Assert.Equal(1, bridge.UpdateCount);

        UiSemanticsNode headingNode = initialTree.Root!.Children[0];
        UiSemanticsNode liveNode = initialTree.Root.Children[1];
        UiSemanticsNode linkNode = initialTree.Root.Children[2];
        UiSemanticsNode textBoxNode = initialTree.Root.Children[3];
        UiSemanticsNode focusableNode = initialTree.Root.Children[4];
        Assert.Equal(UiAccessibleRole.Heading, headingNode.Role);
        Assert.Equal(2, headingNode.HeadingLevel);
        Assert.Equal(UiAccessibleRole.LiveRegion, liveNode.Role);
        Assert.Equal(UiLivePoliteness.Assertive, liveNode.LivePoliteness);
        Assert.Equal(UiAccessibleRole.Link, linkNode.Role);
        Assert.Equal(UiAccessibleRole.TextBox, textBoxNode.Role);
        Assert.Equal(160f, headingNode.Bounds.X);
        Assert.Equal(FlowDirection.RightToLeft, headingNode.ResolvedFlowDirection);
        Assert.NotEqual(Guid.Empty, headingNode.Identity);
        Assert.Equal(heading.SemanticIdentity, headingNode.Identity);
        Assert.Equal(string.Empty, headingNode.Id);
        Assert.True((focusableNode.Actions & UiAccessibilityAction.Focus) != 0);
        Assert.False((textBoxNode.Actions & UiAccessibilityAction.SetValue) != 0);
        Assert.False(host.PerformAccessibilityAction(readOnlyTextBox, UiAccessibilityAction.SetValue, "changed"));
        Assert.Equal("fixed", readOnlyTextBox.Text);
        Assert.Throws<ArgumentOutOfRangeException>(() => heading.HeadingLevel = 7);

        heading.Text = "Preferences";
        Assert.True(host.UpdateAndRender());
        Assert.Equal(2, bridge.UpdateCount);
        Assert.Equal(headingNode.Identity, bridge.LastTree!.Root!.Children[0].Identity);
        Assert.Equal("Preferences", bridge.LastTree.Root.Children[0].Label);
        Assert.False(host.UpdateAndRender());
        Assert.Equal(2, bridge.UpdateCount);
    }

    [Fact]
    public void UiSurfaceHost_RendersFocusRingForNonButtonAndMirrorsRowLayoutInRtl()
    {
        var root = new UiPanel
        {
            Width = 200,
            Height = 48,
            FlexDirection = UiFlexDirection.Row,
            FlowDirection = FlowDirection.RightToLeft,
            Gap = 10
        };
        var first = new UiPanel
        {
            Width = 40,
            Height = 30,
            Focusable = true,
            FocusRingColor = new UiColor(255, 0, 0)
        };
        using var second = new UiButton("Next") { Width = 40, Height = 30 };
        root.AddChild(first);
        root.AddChild(second);

        using var host = new UiSurfaceHost(new SurfaceId(502), "rtl-focus", 200, 48, root);
        host.UpdateAndRender();

        Assert.Equal(160f, first.LayoutRect.X);
        Assert.Equal(110f, second.LayoutRect.X);
        var input = new SimulatedInputState();
        input.PressKey(KeyCode.Tab);
        host.FocusManager.ProcessInput(root, input);
        Assert.Same(first, host.FocusManager.FocusedElement);
        Assert.True(host.UpdateAndRender());

        ReadOnlySpan<byte> pixels = host.Surface.ReadRgba8Pixels();
        int ringPixel = ((int)first.LayoutRect.Y * host.Surface.Width + (int)first.LayoutRect.X) * 4;
        Assert.Equal(255, pixels[ringPixel]);
        Assert.Equal(0, pixels[ringPixel + 1]);
        Assert.Equal(0, pixels[ringPixel + 2]);

        input.NextFrame();
        input.ReleaseKey(KeyCode.Tab);
        input.NextFrame();
        input.PressKey(KeyCode.Tab);
        host.FocusManager.ProcessInput(root, input);
        Assert.Same(second, host.FocusManager.FocusedElement);
        Assert.True(host.UpdateAndRender());

        pixels = host.Surface.ReadRgba8Pixels();
        int secondRingPixel = ((int)second.LayoutRect.Y * host.Surface.Width + (int)second.LayoutRect.X) * 4;
        Assert.Equal(UiColor.Yellow.R, pixels[secondRingPixel]);
        Assert.Equal(UiColor.Yellow.G, pixels[secondRingPixel + 1]);
        Assert.Equal(UiColor.Yellow.B, pixels[secondRingPixel + 2]);

        input.NextFrame();
        input.ReleaseKey(KeyCode.Tab);
        input.NextFrame();
        input.PressKey(KeyCode.Right);
        host.FocusManager.ProcessInput(root, input);
        Assert.Same(first, host.FocusManager.FocusedElement);
    }

    [Fact]
    public void UiSurfaceHost_RejectsUnsupportedHiddenDisabledAndDetachedAccessibilityActions()
    {
        var root = new UiPanel { Width = 200, Height = 100 };
        using var disabled = new UiButton("Disabled") { Enabled = false, Width = 80, Height = 30 };
        using var hidden = new UiButton("Hidden") { Visible = false, Width = 80, Height = 30 };
        using var detached = new UiButton("Detached");
        root.AddChild(disabled);
        root.AddChild(hidden);

        using var host = new UiSurfaceHost(new SurfaceId(503), "semantics-failures", 200, 100, root);
        host.UpdateAndRender();

        UiSemanticTree tree = host.Semantics;
        Assert.Single(tree.Root!.Children);
        Assert.True((tree.Root.Children[0].States & UiAccessibilityState.Disabled) != 0);
        Assert.Equal(UiAccessibilityAction.None, tree.Root.Children[0].Actions);
        Assert.False(host.PerformAccessibilityAction(disabled, UiAccessibilityAction.Invoke));
        Assert.False(host.PerformAccessibilityAction(hidden, UiAccessibilityAction.Invoke));
        Assert.False(host.PerformAccessibilityAction(detached, UiAccessibilityAction.Invoke));
        Assert.False(host.PerformAccessibilityAction(disabled, UiAccessibilityAction.SetValue));
        Assert.False(host.PerformAccessibilityAction(disabled, UiAccessibilityAction.None));
    }

    [Fact]
    public void UiFocusManager_ShiftTabReturnsToPriorControlAndRejectsUnavailableFocusedTargets()
    {
        var root = new UiPanel { Width = 200, Height = 120 };
        var group = new UiPanel { Height = 100 };
        using var first = new UiButton("First") { Width = 80, Height = 24 };
        using var second = new UiButton("Second") { Width = 80, Height = 24 };
        group.AddChild(first);
        group.AddChild(second);
        root.AddChild(group);

        using var host = new UiSurfaceHost(new SurfaceId(506), "focus-invalidation", 200, 120, root);
        host.UpdateAndRender();
        var input = new SimulatedInputState();

        input.PressKey(KeyCode.Tab);
        host.FocusManager.ProcessInput(root, input);
        Assert.Same(first, host.FocusManager.FocusedElement);

        input.NextFrame();
        input.ReleaseKey(KeyCode.Tab);
        input.NextFrame();
        input.PressKey(KeyCode.Tab);
        host.FocusManager.ProcessInput(root, input);
        Assert.Same(second, host.FocusManager.FocusedElement);

        input.NextFrame();
        input.ReleaseKey(KeyCode.Tab);
        input.NextFrame();
        input.PressKey(KeyCode.Shift);
        input.PressKey(KeyCode.Tab);
        host.FocusManager.ProcessInput(root, input);
        Assert.Same(first, host.FocusManager.FocusedElement);

        int clicks = 0;
        using var clickSub = first.Clicked.Subscribe(_ => clicks++);
        group.Enabled = false;
        Assert.False(host.FocusManager.ActivateFocused());
        Assert.Null(host.FocusManager.FocusedElement);
        Assert.False(host.PerformAccessibilityAction(first, UiAccessibilityAction.Invoke));
        Assert.Equal(0, clicks);

        group.Enabled = true;
        host.FocusManager.SetFocus(first);
        Assert.Same(first, host.FocusManager.FocusedElement);
        group.Visible = false;
        Assert.False(host.FocusManager.ActivateFocused());
        Assert.Null(host.FocusManager.FocusedElement);

        group.Visible = true;
        host.FocusManager.SetFocus(first);
        root.RemoveChild(group);
        Assert.False(host.FocusManager.ActivateFocused());
        Assert.Null(host.FocusManager.FocusedElement);
    }

    [Fact]
    public void UiSurfaceHost_DoesNotClickButtonReleasedAfterItIsDetached()
    {
        var root = new UiPanel { Width = 120, Height = 80 };
        var group = new UiPanel { Height = 60 };
        using var button = new UiButton("Remove") { Width = 80, Height = 30 };
        group.AddChild(button);
        root.AddChild(group);
        using var host = new UiSurfaceHost(new SurfaceId(507), "stale-pointer", 120, 80, root);
        host.UpdateAndRender();

        int clicks = 0;
        using var clickSub = button.Clicked.Subscribe(_ => clicks++);
        float x = button.LayoutRect.X + 4f;
        float y = button.LayoutRect.Y + 4f;
        var down = new SurfacePointerEvent(SurfacePointerEventKind.Down, x, y, MouseButton.Left);
        var up = new SurfacePointerEvent(SurfacePointerEventKind.Up, x, y, MouseButton.Left);
        host.Surface.HandlePointerEvent(in down);
        Assert.True(group.RemoveChild(button));
        host.Surface.HandlePointerEvent(in up);
        Assert.Equal(0, clicks);
    }

    [Fact]
    public void UiSurfaceHost_CleanSemanticsQueriesAllocateZeroBytes()
    {
        var root = new UiPanel { Width = 120, Height = 60 };
        using var button = new UiButton("OK") { Width = 60, Height = 24 };
        root.AddChild(button);
        using var host = new UiSurfaceHost(new SurfaceId(504), "semantics-allocation", 120, 60, root);
        var bridge = new RecordingAccessibilityBridge();
        host.AccessibilityBridge = bridge;
        host.UpdateAndRender();
        int bridgeUpdates = bridge.UpdateCount;

        AllocationGate.AssertZeroAllocation(() =>
        {
            UiSemanticTree tree = host.Semantics;
            _ = tree.Version;
            _ = tree.Root!.Children[0].Label.Length;
            _ = host.UpdateAndRender();
        }, warmupFrames: 5, measuredFrames: 20);
        Assert.Equal(bridgeUpdates, bridge.UpdateCount);
    }

    private sealed class RecordingAccessibilityBridge : IAccessibilityBridge
    {
        public int UpdateCount { get; private set; }
        public UiSemanticTree? LastTree { get; private set; }

        public void UpdateTree(UiSemanticTree tree)
        {
            UpdateCount++;
            LastTree = tree;
        }
    }
}
