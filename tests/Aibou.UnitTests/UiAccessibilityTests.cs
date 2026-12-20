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
        label.AccessibleActions = UiAccessibleAction.SetValue;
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

        UiSemanticNode labelNode = tree.Root.Children[0];
        Assert.Equal(UiAccessibleRole.Text, labelNode.Role);
        Assert.Equal("Score: 0", labelNode.Label);
        Assert.Equal("score", labelNode.Id);

        UiSemanticNode buttonNode = tree.Root.Children[1];
        Assert.Equal(UiAccessibleRole.Button, buttonNode.Role);
        Assert.Equal("Add point", buttonNode.Label);
        Assert.Equal(UiAccessibleAction.Invoke | UiAccessibleAction.Focus, buttonNode.Actions);

        int clicks = 0;
        using var clickSub = button.Clicked.Subscribe(_ => clicks++);
        Assert.True(host.PerformAccessibilityAction(button, UiAccessibleAction.Invoke));
        Assert.Equal(1, clicks);
        Assert.True(host.PerformAccessibilityAction(button, UiAccessibleAction.Focus));
        Assert.Same(button, host.FocusManager.FocusedElement);

        Assert.True(host.PerformAccessibilityAction(label, UiAccessibleAction.SetValue, "Score: 1"));
        Assert.Equal("Score: 1", host.Semantics.Root!.Children[0].Value);
        Assert.True(bridge.UpdateCount >= 2);
        Assert.True((host.Semantics.Root.Children[1].States & UiAccessibleState.Focused) != 0);
    }

    [Fact]
    public void UiSurfaceHost_RendersFocusRingForNonButtonAndMirrorsRowLayoutInRtl()
    {
        var root = new UiPanel
        {
            Width = 200,
            Height = 48,
            FlexDirection = UiFlexDirection.Row,
            FlowDirection = UiFlowDirection.RightToLeft,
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
        Assert.True((tree.Root.Children[0].States & UiAccessibleState.Disabled) != 0);
        Assert.Equal(UiAccessibleAction.None, tree.Root.Children[0].Actions);
        Assert.False(host.PerformAccessibilityAction(disabled, UiAccessibleAction.Invoke));
        Assert.False(host.PerformAccessibilityAction(hidden, UiAccessibleAction.Invoke));
        Assert.False(host.PerformAccessibilityAction(detached, UiAccessibleAction.Invoke));
        Assert.False(host.PerformAccessibilityAction(disabled, UiAccessibleAction.SetValue));
        Assert.False(host.PerformAccessibilityAction(disabled, UiAccessibleAction.None));
    }

    [Fact]
    public void UiSurfaceHost_CleanSemanticsQueriesAllocateZeroBytes()
    {
        var root = new UiPanel { Width = 120, Height = 60 };
        using var button = new UiButton("OK") { Width = 60, Height = 24 };
        root.AddChild(button);
        using var host = new UiSurfaceHost(new SurfaceId(504), "semantics-allocation", 120, 60, root);
        host.UpdateAndRender();

        AllocationGate.AssertZeroAllocation(() =>
        {
            UiSemanticTree tree = host.Semantics;
            _ = tree.Version;
            _ = tree.Root!.Children[0].Label.Length;
            _ = host.UpdateAndRender();
        }, warmupFrames: 5, measuredFrames: 20);
    }

    private sealed class RecordingAccessibilityBridge : IUiAccessibilityBridge
    {
        public int UpdateCount { get; private set; }

        public void UpdateTree(UiSemanticTree tree)
        {
            UpdateCount++;
        }
    }
}
