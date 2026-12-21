using Aibou.Drawing;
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
    public void UiSurfaceHost_PlatformTransportPublishesRetainedTreeRoutesActionsAndDetaches()
    {
        var root = new UiPanel { Width = 160, Height = 80, FlowDirection = FlowDirection.RightToLeft };
        var liveRegion = new UiText("Ready")
        {
            AccessibleRole = UiAccessibleRole.LiveRegion,
            LivePoliteness = UiLivePoliteness.Polite,
            AccessibleStates = UiAccessibilityState.Selected |
                UiAccessibilityState.Checked |
                UiAccessibilityState.Expanded |
                UiAccessibilityState.Collapsed |
                UiAccessibilityState.ReadOnly |
                UiAccessibilityState.Required |
                UiAccessibilityState.Invalid |
                UiAccessibilityState.Busy,
            Height = 20
        };
        using var button = new UiButton("Open") { Width = 80, Height = 24 };
        root.AddChild(liveRegion);
        root.AddChild(button);
        using var host = new UiSurfaceHost(new SurfaceId(508), "native-accessibility", 160, 80, root);
        var transport = new RecordingAccessibilityTransport();
        PlatformAccessibilityBridge bridge = host.ConnectAccessibilityTransport(transport);

        AccessibilityTreeSnapshot initial = Assert.IsType<AccessibilityTreeSnapshot>(transport.Tree);
        Assert.True(bridge.IsAttached);
        Assert.Equal(PlatformAccessibilityRole.Panel, initial.Root!.Role);
        Assert.Equal(PlatformAccessibilityFlowDirection.RightToLeft, initial.Root.FlowDirection);
        Assert.Equal(2, initial.Root!.Children.Count);
        AccessibilityNodeSnapshot buttonNode = initial.Root.Children[1];
        Assert.Equal(button.SemanticIdentity, buttonNode.StableId);
        Assert.Equal(PlatformAccessibilityRole.Button, buttonNode.Role);
        Assert.Equal(PlatformAccessibilityAction.Invoke | PlatformAccessibilityAction.Focus, buttonNode.Actions);
        Assert.Equal(PlatformAccessibilityFlowDirection.RightToLeft, buttonNode.FlowDirection);
        Assert.Equal(PlatformAccessibilityPoliteness.Polite, initial.Root.Children[0].Politeness);
        Assert.Equal(
            PlatformAccessibilityState.Selected |
                PlatformAccessibilityState.Checked |
                PlatformAccessibilityState.Expanded |
                PlatformAccessibilityState.Collapsed |
                PlatformAccessibilityState.ReadOnly |
                PlatformAccessibilityState.Required |
                PlatformAccessibilityState.Invalid |
                PlatformAccessibilityState.Busy,
            initial.Root.Children[0].States);

        int clicks = 0;
        using var clickSub = button.Clicked.Subscribe(_ => clicks++);
        Assert.True(transport.RequestAction(new AccessibilityActionRequest(
            initial.Version, button.SemanticIdentity, PlatformAccessibilityAction.Invoke)));
        Assert.Equal(1, clicks);
        Assert.True(transport.RequestAction(new AccessibilityActionRequest(
            initial.Version, button.SemanticIdentity, PlatformAccessibilityAction.Focus)));
        Assert.Same(button, host.FocusManager.FocusedElement);
        Assert.True((transport.Tree!.Root!.Children[1].States & PlatformAccessibilityState.Focused) != 0);

        liveRegion.Text = "Saved";
        UiSemanticTree updated = host.Semantics;
        Assert.Equal(updated.Version, transport.Tree!.Version);
        Assert.Equal(button.SemanticIdentity, transport.Tree.Root!.Children[1].StableId);
        Assert.Contains(transport.Announcements, announcement => announcement.Text == "Saved");
        Assert.False(transport.RequestAction(new AccessibilityActionRequest(
            updated.Version, button.SemanticIdentity, PlatformAccessibilityAction.SetValue, "unsupported")));
        button.Enabled = false;
        UiSemanticTree disabledTree = host.Semantics;
        Assert.True((transport.Tree!.Root!.Children[1].States & PlatformAccessibilityState.Disabled) != 0);
        Assert.False(transport.RequestAction(new AccessibilityActionRequest(
            disabledTree.Version, button.SemanticIdentity, PlatformAccessibilityAction.Invoke)));
        Assert.Equal(1, clicks);

        Assert.False(transport.RequestAction(new AccessibilityActionRequest(
            initial.Version, button.SemanticIdentity, PlatformAccessibilityAction.Invoke)));
        Assert.Equal(1, clicks);

        host.Dispose();
        Assert.Equal(1, transport.DetachCount);
        Assert.False(bridge.IsAttached);
        Assert.False(transport.RequestAction(new AccessibilityActionRequest(
            updated.Version, button.SemanticIdentity, PlatformAccessibilityAction.Invoke)));
    }

    [Fact]
    public void UiSurfaceHost_PlatformTextSessionRoundTripsUtf16SelectionCompositionAndCaret()
    {
        var root = new UiPanel { Width = 200, Height = 80 };
        var textBox = new UiTextBox("A😀B") { Width = 160, Height = 24, Padding = new UiThickness(2) };
        textBox.SelectionStart = 3;
        root.AddChild(textBox);
        using var host = new UiSurfaceHost(new SurfaceId(509), "native-text-input", 200, 80, root);
        var transport = new RecordingAccessibilityTransport();
        PlatformAccessibilityBridge bridge = host.ConnectAccessibilityTransport(transport);
        AccessibilityTreeSnapshot tree = transport.Tree!;
        Assert.Equal(PlatformAccessibilityRole.TextBox, tree.Root!.Children[0].Role);

        Assert.True(transport.RequestAction(new AccessibilityActionRequest(
            tree.Version, textBox.SemanticIdentity, PlatformAccessibilityAction.Focus)));
        Assert.True(transport.TextInput.HasValue);
        AccessibilityTextInputSnapshot session = transport.TextInput.GetValueOrDefault();
        Assert.Equal("A😀B", session.Text);
        Assert.Equal(3, session.SelectionStart);
        Assert.Equal(0, session.SelectionLength);
        Assert.Equal(textBox.SemanticIdentity, session.StableId);
        Assert.Equal(textBox.LayoutRect.X + 2 + 6.5f, session.CaretBounds.X);
        Assert.Equal(1, transport.BeginTextInputCount);
        Assert.Equal(0, transport.UpdateTextInputCount);

        ulong editVersion = transport.Tree!.Version;
        Assert.True(transport.RequestTextEdit(new AccessibilityTextEditEvent(
            editVersion,
            textBox.SemanticIdentity,
            "x😀y",
            3,
            1,
            "Z",
            2,
            1)));
        Assert.Equal("x😀y", textBox.Text);
        Assert.Equal(3, textBox.SelectionStart);
        Assert.Equal(1, textBox.SelectionLength);
        Assert.Equal("Z", textBox.CompositionText);
        Assert.Equal(1, textBox.CompositionStart);
        Assert.Equal(2, textBox.CompositionLength);
        Assert.Equal(textBox.SelectionStart, transport.TextInput!.Value.SelectionStart);
        Assert.Equal("Z", transport.TextInput.Value.CompositionText);
        Assert.True(bridge.LastOperationSucceeded);

        ulong selectionVersion = transport.Tree!.Version;
        Assert.True(transport.RequestTextEdit(new AccessibilityTextEditEvent(
            selectionVersion,
            textBox.SemanticIdentity,
            "must-not-replace",
            2,
            0,
            "ignored",
            0,
            0,
            AccessibilityTextEditKind.Selection)));
        Assert.Equal("x😀y", textBox.Text);
        Assert.Equal(1, textBox.SelectionStart);
        Assert.Equal(0, textBox.SelectionLength);
        Assert.Equal("Z", textBox.CompositionText);

        ulong cancelVersion = transport.Tree!.Version;
        Assert.True(transport.RequestTextEdit(new AccessibilityTextEditEvent(
            cancelVersion,
            textBox.SemanticIdentity,
            "must-not-replace",
            1,
            1,
            "ignored",
            0,
            0,
            AccessibilityTextEditKind.CancelComposition)));
        Assert.Equal("x😀y", textBox.Text);
        Assert.Equal(1, textBox.SelectionStart);
        Assert.Equal(2, textBox.SelectionLength);
        Assert.Equal(string.Empty, textBox.CompositionText);

        ulong invalidVersion = transport.Tree!.Version;
        Assert.False(transport.RequestTextEdit(new AccessibilityTextEditEvent(
            invalidVersion,
            textBox.SemanticIdentity,
            "invalid-kind",
            0,
            0,
            string.Empty,
            0,
            0,
            (AccessibilityTextEditKind)99)));
        Assert.Equal("x😀y", textBox.Text);

        ulong commitVersion = transport.Tree!.Version;
        Assert.True(transport.RequestTextEdit(new AccessibilityTextEditEvent(
            commitVersion,
            textBox.SemanticIdentity,
            "committed",
            4,
            0,
            "ignored",
            0,
            0,
            AccessibilityTextEditKind.Commit)));
        Assert.Equal("committed", textBox.Text);
        Assert.Equal(string.Empty, textBox.CompositionText);

        ulong staleVersion = editVersion;
        Assert.False(transport.RequestTextEdit(new AccessibilityTextEditEvent(
            staleVersion,
            textBox.SemanticIdentity,
            "stale",
            0,
            0,
            string.Empty,
            0,
            0)));
        Assert.Equal("committed", textBox.Text);

        Assert.True(transport.RequestAction(new AccessibilityActionRequest(
            transport.Tree!.Version, textBox.SemanticIdentity, PlatformAccessibilityAction.SetValue, "changed")));
        Assert.Equal("changed", textBox.Text);
        host.Dispose();
        Assert.Equal(1, transport.EndTextInputCount);
    }

    [Fact]
    public void UiTextInput_RoutesUnicodeEditingSelectionCompositionAndNativeTextSessions()
    {
        var textBox = new UiTextInput("A👩‍🚀B") { Width = 180, Height = 24, Padding = new UiThickness(2) };
        using var host = new UiSurfaceHost(new SurfaceId(520), "editable-text", 200, 48, textBox);
        host.UpdateAndRender();
        host.FocusManager.SetFocus(textBox);

        textBox.Select(1, 0);
        var shiftRight = new SurfaceKeyEvent(KeyCode.Right, true, SurfaceKeyModifiers.Shift);
        host.Surface.HandleKeyEvent(in shiftRight);
        Assert.Equal(1, textBox.SelectionStart);
        Assert.Equal(5, textBox.SelectionLength);
        Assert.Equal(6, textBox.CaretIndex);

        var committed = new SurfaceTextInputEvent("Z");
        host.Surface.HandleTextInput(in committed);
        Assert.Equal("AZB", textBox.Text);
        Assert.Equal(2, textBox.CaretIndex);

        Assert.True(host.UpdateAndRender());
        textBox.CompositionText = "IME";
        textBox.CompositionStart = 1;
        textBox.CompositionLength = 1;
        Assert.True(host.UpdateAndRender());
        AssertPixelColorExists(host.Surface.ReadRgba8Pixels(), host.Surface.Width, host.Surface.Height, UiColor.Yellow);

        textBox.IsReadOnly = true;
        var readOnlyCommit = new SurfaceTextInputEvent("ignored");
        host.Surface.HandleTextInput(in readOnlyCommit);
        Assert.Equal("AZB", textBox.Text);

        textBox.IsReadOnly = false;
        var transport = new RecordingAccessibilityTransport();
        host.ConnectAccessibilityTransport(transport);
        AccessibilityTreeSnapshot tree = transport.Tree!;
        Assert.True(transport.RequestAction(new AccessibilityActionRequest(
            tree.Version, textBox.SemanticIdentity, PlatformAccessibilityAction.Focus)));
        Assert.True(transport.TextInput.HasValue);

        ulong editVersion = transport.Tree!.Version;
        Assert.True(transport.RequestTextEdit(new AccessibilityTextEditEvent(
            editVersion, textBox.SemanticIdentity, "Native", 6, 0, string.Empty, 0, 0,
            AccessibilityTextEditKind.Commit)));
        var duplicateCommit = new SurfaceTextInputEvent("not-duplicated");
        var duplicateDelete = new SurfaceKeyEvent(KeyCode.Backspace, true);
        host.Surface.HandleTextInput(in duplicateCommit);
        host.Surface.HandleKeyEvent(in duplicateDelete);
        Assert.Equal("Native", textBox.Text);

        host.FocusManager.SetFocus(null);
        _ = host.Semantics;
        host.AccessibilityBridge = null;
        host.FocusManager.SetFocus(textBox);
        var afterNativeSession = new SurfaceTextInputEvent("!");
        host.Surface.HandleTextInput(in afterNativeSession);
        Assert.Equal("Native!", textBox.Text);

        var rtlInput = new UiTextInput("AB") { Width = 80, Height = 24, FlowDirection = FlowDirection.RightToLeft };
        using var rtlHost = new UiSurfaceHost(new SurfaceId(521), "rtl-input", 80, 24, rtlInput);
        rtlHost.UpdateAndRender();
        rtlHost.FocusManager.SetFocus(rtlInput);
        rtlInput.Select(1, 0);
        var rtlRight = new SurfaceKeyEvent(KeyCode.Right, true);
        rtlHost.Surface.HandleKeyEvent(in rtlRight);
        Assert.Equal(0, rtlInput.CaretIndex);
    }

    [Fact]
    public void UiSurfaceHost_ShapedHitTestingPaintsSelectionAndFindBarNavigatesMatches()
    {
        var input = new UiTextInput("IWW") { Width = 100, Height = 24 };
        using var host = new UiSurfaceHost(new SurfaceId(522), "shaped-text", 100, 40, input);
        host.UpdateAndRender();
        AssertPixelColorAt(host.Surface.ReadRgba8Pixels(), host.Surface.Width, 1, 1, UiColor.White);
        AssertPixelColorAt(host.Surface.ReadRgba8Pixels(), host.Surface.Width, 0, 1, UiColor.Transparent);

        var down = new SurfacePointerEvent(SurfacePointerEventKind.Down, 8, 8, MouseButton.Left);
        var up = new SurfacePointerEvent(SurfacePointerEventKind.Up, 8, 8, MouseButton.Left);
        host.Surface.HandlePointerEvent(in down);
        host.Surface.HandlePointerEvent(in up);
        Assert.Equal(2, input.CaretIndex);

        input.Select(1, 1);
        Assert.Equal(1, input.SelectionLength);
        Assert.True(host.UpdateAndRender());
        AssertPixelColorExists(host.Surface.ReadRgba8Pixels(), host.Surface.Width, host.Surface.Height, UiColor.Blue);

        var ctrlF = new SurfaceKeyEvent(KeyCode.F, true, SurfaceKeyModifiers.Control);
        host.Surface.HandleKeyEvent(in ctrlF);
        Assert.True(host.IsFindOpen);
        var query = new SurfaceTextInputEvent("ww");
        host.Surface.HandleTextInput(in query);
        Assert.Equal("ww", host.FindQuery);
        Assert.Equal(1, host.FindMatchStart);
        Assert.True(host.UpdateAndRender());
        AssertPixelColorAt(host.Surface.ReadRgba8Pixels(), host.Surface.Width, 3, 1, UiColor.Yellow);

        var enter = new SurfaceKeyEvent(KeyCode.Enter, true);
        host.Surface.HandleKeyEvent(in enter);
        Assert.Equal(1, host.FindMatchStart);
        var escape = new SurfaceKeyEvent(KeyCode.Escape, true);
        host.Surface.HandleKeyEvent(in escape);
        Assert.False(host.IsFindOpen);
        Assert.True(host.UpdateAndRender());

        var selectable = new UiSelectableText("select") { Width = 100, Height = 20 };
        using var selectionHost = new UiSurfaceHost(new SurfaceId(525), "selectable-drag", 100, 24, selectable);
        selectionHost.UpdateAndRender();
        var dragStart = new SurfacePointerEvent(SurfacePointerEventKind.Down, 1, 5, MouseButton.Left);
        var dragMove = new SurfacePointerEvent(SurfacePointerEventKind.Move, 40, 5);
        var dragEnd = new SurfacePointerEvent(SurfacePointerEventKind.Up, 40, 5, MouseButton.Left);
        selectionHost.Surface.HandlePointerEvent(in dragStart);
        selectionHost.Surface.HandlePointerEvent(in dragMove);
        selectionHost.Surface.HandlePointerEvent(in dragEnd);
        Assert.Equal(0, selectable.SelectionStart);
        Assert.Equal(6, selectable.SelectionLength);

        var fallbackInput = new UiTextInput("IWW") { Width = 100, Height = 24 };
        using var fallbackHost = new UiSurfaceHost(new SurfaceId(526), "bitmap-fallback", 100, 24, fallbackInput)
        {
            TextShaper = new FailingTextShaper()
        };
        fallbackHost.UpdateAndRender();
        fallbackHost.Surface.HandlePointerEvent(in down);
        Assert.Equal(1, fallbackInput.CaretIndex);
    }

    [Fact]
    public void UiSurfaceHost_ClipboardIgnoresStalePasteAndHandlesUnavailableClipboard()
    {
        var input = new UiTextInput("A") { Width = 100, Height = 24 };
        using var host = new UiSurfaceHost(new SurfaceId(523), "clipboard-stale", 100, 40, input)
        {
            Clipboard = new DeferredClipboard()
        };
        host.UpdateAndRender();
        host.FocusManager.SetFocus(input);
        input.Select(1, 0);

        var clipboard = (DeferredClipboard)host.Clipboard!;
        input.Select(0, 1);
        var copy = new SurfaceKeyEvent(KeyCode.C, true, SurfaceKeyModifiers.Control);
        host.Surface.HandleKeyEvent(in copy);
        Assert.Equal("A", clipboard.LastWrittenText);
        Assert.True(host.LastClipboardOperationSucceeded);

        input.Select(1, 0);
        var paste = new SurfaceKeyEvent(KeyCode.V, true, SurfaceKeyModifiers.Control);
        host.Surface.HandleKeyEvent(in paste);
        var interveningText = new SurfaceTextInputEvent("B");
        host.Surface.HandleTextInput(in interveningText);
        clipboard.CompleteRead("stale");
        Assert.Equal("AB", input.Text);

        host.Clipboard = new DeferredClipboard { FailRead = true };
        host.Surface.HandleKeyEvent(in paste);
        Assert.False(host.LastClipboardOperationSucceeded);
        Assert.Equal("AB", input.Text);
    }

    [Fact]
    public void UiSurfaceHost_CleanTextInputFramesAllocateNothing()
    {
        var input = new UiTextInput("Allocation gate text") { Width = 160, Height = 24 };
        using var host = new UiSurfaceHost(new SurfaceId(524), "text-allocation", 160, 40, input);
        host.UpdateAndRender();
        host.FocusManager.SetFocus(input);
        host.UpdateAndRender();

        AllocationGate.AssertZeroAllocation(() => _ = host.UpdateAndRender(), warmupFrames: 5, measuredFrames: 20);
    }

    [Fact]
    public void UiSurfaceHost_RtlHitTestingUsesTheRetainedShapedRun()
    {
        var input = new UiTextInput("IWW")
        {
            Width = 40,
            Height = 24,
            FlowDirection = FlowDirection.RightToLeft
        };
        using var host = new UiSurfaceHost(new SurfaceId(527), "rtl-shaped-hit", 40, 24, input);
        host.UpdateAndRender();
        AssertPixelColorAt(host.Surface.ReadRgba8Pixels(), host.Surface.Width, 37, 1, UiColor.White);

        var down = new SurfacePointerEvent(SurfacePointerEventKind.Down, 39, 8, MouseButton.Left);
        host.Surface.HandlePointerEvent(in down);

        Assert.Equal(0, input.CaretIndex);
    }

    [Fact]
    public void UiSurfaceHost_BitmapFallbackKeepsFontScaleGeometryForCaretAndAccessibility()
    {
        var root = new UiPanel { Width = 80, Height = 24 };
        var textBox = new UiTextBox("  ")
        {
            Width = 80,
            Height = 24,
            FontScale = 2,
            TextColor = UiColor.Red
        };
        root.AddChild(textBox);
        using var host = new UiSurfaceHost(new SurfaceId(532), "scaled-bitmap-geometry", 80, 24, root)
        {
            TextShaper = new FailingTextShaper()
        };
        host.UpdateAndRender();

        var down = new SurfacePointerEvent(SurfacePointerEventKind.Down, 15, 8, MouseButton.Left);
        host.Surface.HandlePointerEvent(in down);
        Assert.Equal(1, textBox.CaretIndex);
        Assert.True(host.UpdateAndRender());
        AssertPixelColorAt(host.Surface.ReadRgba8Pixels(), host.Surface.Width, 12, 2, UiColor.Red);
        AssertPixelColorAt(host.Surface.ReadRgba8Pixels(), host.Surface.Width, 8, 2, UiColor.Transparent);

        var transport = new RecordingAccessibilityTransport();
        host.ConnectAccessibilityTransport(transport);
        Assert.True(transport.TextInput.HasValue);
        Assert.Equal(textBox.LayoutRect.X + 12f, transport.TextInput.Value.CaretBounds.X);
    }

    [Fact]
    public void UiSurfaceHost_ReverseSearchFindsPreviousMulticharacterMatchAndSkipsHiddenAncestors()
    {
        var root = new UiPanel { Width = 160, Height = 48 };
        var text = new UiText("xxAB xxAB") { Width = 150, Height = 20 };
        root.AddChild(text);
        using var host = new UiSurfaceHost(new SurfaceId(528), "reverse-find", 160, 48, root);
        host.OpenFind();
        var query = new SurfaceTextInputEvent("AB");
        host.Surface.HandleTextInput(in query);

        Assert.Equal(2, host.FindMatchStart);
        Assert.True(host.FindNext(reverse: true));
        Assert.Equal(7, host.FindMatchStart);
        Assert.True(host.FindNext(reverse: true));
        Assert.Equal(2, host.FindMatchStart);

        var hiddenRoot = new UiPanel { Width = 120, Height = 48, Visible = false };
        hiddenRoot.AddChild(new UiText("hidden AB") { Width = 100, Height = 20 });
        using var hiddenHost = new UiSurfaceHost(new SurfaceId(529), "hidden-find", 120, 48, hiddenRoot);
        hiddenHost.OpenFind();
        hiddenHost.Surface.HandleTextInput(in query);

        Assert.False(hiddenHost.FindNext());
        Assert.Equal(-1, hiddenHost.FindMatchStart);
    }

    [Fact]
    public void UiSurfaceHost_RendersSelectionRectanglesBeyondTheInlineBuffer()
    {
        string text = string.Join('\n', Enumerable.Repeat("X", 80));
        var selectable = new UiSelectableText(text) { Width = 40, Height = 1000 };
        selectable.SelectionTextColor = UiColor.Blue;
        using var host = new UiSurfaceHost(new SurfaceId(530), "long-selection", 40, 1000, selectable);
        host.UpdateAndRender();
        var dragStart = new SurfacePointerEvent(SurfacePointerEventKind.Down, 0, 1, MouseButton.Left);
        var dragMove = new SurfacePointerEvent(SurfacePointerEventKind.Move, 30, 12 * 79 + 1);
        var dragEnd = new SurfacePointerEvent(SurfacePointerEventKind.Up, 30, 12 * 79 + 1, MouseButton.Left);
        host.Surface.HandlePointerEvent(in dragStart);
        host.Surface.HandlePointerEvent(in dragMove);
        host.Surface.HandlePointerEvent(in dragEnd);

        Assert.True(host.UpdateAndRender());
        Assert.Equal(text.Length, selectable.SelectionLength);
        AssertPixelColorAt(host.Surface.ReadRgba8Pixels(), host.Surface.Width, 2, 12 * 79 + 1, UiColor.Blue);
    }

    [Fact]
    public void UiSurfaceHost_CachesFailedShapingAcrossIdleFramesWithoutAllocations()
    {
        var input = new UiTextInput("Fallback") { Width = 100, Height = 24 };
        var shaper = new FailingTextShaper();
        using var host = new UiSurfaceHost(new SurfaceId(531), "failed-shaper-allocation", 100, 40, input)
        {
            TextShaper = shaper
        };
        host.UpdateAndRender();

        Assert.Equal(1, shaper.CallCount);
        AllocationGate.AssertZeroAllocation(() => _ = host.UpdateAndRender(), warmupFrames: 5, measuredFrames: 20);
        Assert.Equal(1, shaper.CallCount);
    }

    [Fact]
    public void UiSurfaceHost_PlatformTransportFailuresDetachAndCleanFramesAllocateNothing()
    {
        var root = new UiPanel { Width = 120, Height = 60 };
        var textBox = new UiTextBox("Input") { Width = 90, Height = 24 };
        using var button = new UiButton("OK") { Width = 60, Height = 24 };
        root.AddChild(textBox);
        root.AddChild(button);
        using var host = new UiSurfaceHost(new SurfaceId(510), "native-accessibility-failure", 120, 60, root);
        var transport = new RecordingAccessibilityTransport();
        PlatformAccessibilityBridge bridge = host.ConnectAccessibilityTransport(transport);
        Assert.True(transport.RequestAction(new AccessibilityActionRequest(
            transport.Tree!.Version, textBox.SemanticIdentity, PlatformAccessibilityAction.Focus)));
        Assert.True(transport.TextInput.HasValue);
        host.UpdateAndRender();
        int updates = transport.UpdateCount;

        AllocationGate.AssertZeroAllocation(() =>
        {
            _ = host.Semantics;
            _ = host.UpdateAndRender();
        }, warmupFrames: 5, measuredFrames: 20);
        Assert.Equal(updates, transport.UpdateCount);

        transport.FailUpdates = true;
        button.Label = "Updated";
        _ = host.Semantics;
        Assert.False(bridge.IsAttached);
        Assert.False(bridge.LastOperationSucceeded);
        Assert.Equal(1, transport.DetachCount);
        Assert.Equal(1, transport.EndTextInputCount);
        Assert.False(transport.TextInput.HasValue);
        Assert.False(transport.RequestAction(new AccessibilityActionRequest(
            transport.Tree!.Version, button.SemanticIdentity, PlatformAccessibilityAction.Invoke)));
    }

    [Fact]
    public void UiSurfaceHost_ReadOnlyTextBoxesDoNotStartOrAcceptNativeTextSessions()
    {
        var root = new UiPanel { Width = 160, Height = 80 };
        var textBox = new UiTextBox("Read only")
        {
            Width = 120,
            Height = 24,
            AccessibleStates = UiAccessibilityState.ReadOnly
        };
        root.AddChild(textBox);
        using var host = new UiSurfaceHost(new SurfaceId(511), "readonly-text-input", 160, 80, root);
        var transport = new RecordingAccessibilityTransport();
        PlatformAccessibilityBridge bridge = host.ConnectAccessibilityTransport(transport);
        AccessibilityTreeSnapshot tree = transport.Tree!;

        Assert.True(transport.RequestAction(new AccessibilityActionRequest(
            tree.Version, textBox.SemanticIdentity, PlatformAccessibilityAction.Focus)));
        Assert.False(transport.TextInput.HasValue);
        Assert.Equal(0, transport.BeginTextInputCount);
        Assert.False(transport.RequestAction(new AccessibilityActionRequest(
            transport.Tree!.Version, textBox.SemanticIdentity, PlatformAccessibilityAction.SetValue, "changed")));
        Assert.False(transport.RequestTextEdit(new AccessibilityTextEditEvent(
            transport.Tree.Version,
            textBox.SemanticIdentity,
            "changed",
            0,
            0,
            string.Empty,
            0,
            0)));
        Assert.Equal("Read only", textBox.Text);
        Assert.True(bridge.IsAttached);
    }

    [Fact]
    public void UiSurfaceHost_FailedTextSessionBeginLeavesNoActiveSessionAndCanRetry()
    {
        var root = new UiPanel { Width = 160, Height = 80 };
        var textBox = new UiTextBox("Type") { Width = 120, Height = 24 };
        root.AddChild(textBox);
        using var host = new UiSurfaceHost(new SurfaceId(512), "failed-text-session", 160, 80, root);
        var transport = new RecordingAccessibilityTransport { FailBeginTextInput = true };
        PlatformAccessibilityBridge bridge = host.ConnectAccessibilityTransport(transport);

        Assert.True(transport.RequestAction(new AccessibilityActionRequest(
            transport.Tree!.Version, textBox.SemanticIdentity, PlatformAccessibilityAction.Focus)));
        Assert.False(transport.TextInput.HasValue);
        Assert.Equal(1, transport.BeginTextInputCount);
        Assert.Equal(0, transport.UpdateTextInputCount);
        Assert.False(bridge.LastOperationSucceeded);
        Assert.False(transport.RequestTextEdit(new AccessibilityTextEditEvent(
            transport.Tree!.Version,
            textBox.SemanticIdentity,
            "not accepted",
            0,
            0,
            string.Empty,
            0,
            0)));

        transport.FailBeginTextInput = false;
        textBox.SelectionStart = 1;
        _ = host.Semantics;
        Assert.True(transport.TextInput.HasValue);
        Assert.Equal(2, transport.BeginTextInputCount);
        Assert.Equal(0, transport.UpdateTextInputCount);
        Assert.True(bridge.LastOperationSucceeded);
    }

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

    private sealed class RecordingAccessibilityTransport : IPlatformAccessibilityTransport
    {
        private Func<AccessibilityActionRequest, bool>? _actionHandler;
        private Func<AccessibilityTextEditEvent, bool>? _textEditHandler;

        public AccessibilityTreeSnapshot? Tree { get; private set; }
        public AccessibilityTextInputSnapshot? TextInput { get; private set; }
        public List<AccessibilityAnnouncement> Announcements { get; } = [];
        public int UpdateCount { get; private set; }
        public int DetachCount { get; private set; }
        public int EndTextInputCount { get; private set; }
        public int BeginTextInputCount { get; private set; }
        public int UpdateTextInputCount { get; private set; }
        public bool FailUpdates { get; set; }
        public bool FailBeginTextInput { get; set; }

        public bool Attach(
            AccessibilityTreeSnapshot tree,
            Func<AccessibilityActionRequest, bool> actionHandler,
            Func<AccessibilityTextEditEvent, bool> textEditHandler)
        {
            Tree = tree;
            _actionHandler = actionHandler;
            _textEditHandler = textEditHandler;
            return true;
        }

        public bool UpdateTree(AccessibilityTreeSnapshot tree)
        {
            UpdateCount++;
            if (FailUpdates)
            {
                return false;
            }

            Tree = tree;
            return true;
        }

        public bool Announce(AccessibilityAnnouncement announcement)
        {
            Announcements.Add(announcement);
            return true;
        }

        public bool BeginTextInput(AccessibilityTextInputSnapshot snapshot)
        {
            BeginTextInputCount++;
            if (FailBeginTextInput)
            {
                return false;
            }

            TextInput = snapshot;
            return true;
        }

        public bool UpdateTextInput(AccessibilityTextInputSnapshot snapshot)
        {
            UpdateTextInputCount++;
            TextInput = snapshot;
            return true;
        }

        public void EndTextInput(Guid stableId)
        {
            EndTextInputCount++;
            TextInput = null;
        }

        public void Detach()
        {
            DetachCount++;
            _actionHandler = null;
            _textEditHandler = null;
        }

        public bool RequestAction(AccessibilityActionRequest request) =>
            _actionHandler?.Invoke(request) ?? false;

        public bool RequestTextEdit(AccessibilityTextEditEvent edit) =>
            _textEditHandler?.Invoke(edit) ?? false;
    }

    private sealed class DeferredClipboard : IClipboard
    {
        private readonly TaskCompletionSource<string?> _read = new();

        public bool FailRead { get; init; }
        public string? LastWrittenText { get; private set; }

        public ValueTask<string?> ReadTextAsync() => FailRead
            ? ValueTask.FromException<string?>(new InvalidOperationException("Clipboard unavailable."))
            : new ValueTask<string?>(_read.Task);

        public ValueTask<bool> WriteTextAsync(string text)
        {
            LastWrittenText = text;
            return ValueTask.FromResult(true);
        }

        public void CompleteRead(string? text) => _read.SetResult(text);
    }

    private sealed class FailingTextShaper : IDrawingTextShaper
    {
        public int CallCount { get; private set; }

        public DrawingGlyphRun Shape(ReadOnlySpan<char> text, in DrawingTextStyle style)
        {
            CallCount++;
            throw new InvalidOperationException("The font face is unavailable.");
        }

        public DrawingTextMetrics Measure(ReadOnlySpan<char> text, in DrawingTextStyle style, float maxWidth = float.PositiveInfinity) =>
            throw new InvalidOperationException("The font face is unavailable.");
    }

    private static void AssertPixelColorExists(
        ReadOnlySpan<byte> pixels,
        int width,
        int height,
        UiColor color)
    {
        int matchingRgb = 0;
        for (int py = 0; py < height; py++)
        {
            for (int px = 0; px < width; px++)
            {
                int offset = ((py * width) + px) * 4;
                if (pixels[offset] == color.R && pixels[offset + 1] == color.G && pixels[offset + 2] == color.B)
                {
                    matchingRgb++;
                }

                if (pixels[offset] == color.R && pixels[offset + 1] == color.G &&
                    pixels[offset + 2] == color.B && pixels[offset + 3] == color.A)
                {
                    return;
                }
            }
        }

        Assert.Fail($"Expected rendered pixel color {color} in the {width}x{height} surface (matching RGB pixels: {matchingRgb}).");
    }

    private static void AssertPixelColorAt(
        ReadOnlySpan<byte> pixels,
        int width,
        int x,
        int y,
        UiColor expected)
    {
        int offset = ((y * width) + x) * 4;
        Assert.Equal(expected.R, pixels[offset]);
        Assert.Equal(expected.G, pixels[offset + 1]);
        Assert.Equal(expected.B, pixels[offset + 2]);
        Assert.Equal(expected.A, pixels[offset + 3]);
    }
}
