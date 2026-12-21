using Aibou.Platform;

namespace Aibou.UI;

/// <summary>Adapts retained UI semantics and actions to a platform-neutral native accessibility transport.</summary>
public sealed class PlatformAccessibilityBridge : IAccessibilityBridge, IDisposable
{
    private readonly UiSurfaceHost _host;
    private readonly IPlatformAccessibilityTransport _transport;
    private readonly Func<AccessibilityActionRequest, bool> _actionHandler;
    private readonly Func<AccessibilityTextEditEvent, bool> _textEditHandler;
    private readonly Dictionary<Guid, UiElement> _elements = [];
    private readonly Dictionary<Guid, LiveText> _previousLiveText = [];
    private UiTextBox? _activeTextBox;
    private AccessibilityTreeSnapshot? _currentTree;
    private bool _hasPublishedTree;
    private bool _disposed;

    internal PlatformAccessibilityBridge(UiSurfaceHost host, IPlatformAccessibilityTransport transport)
    {
        _host = host;
        _transport = transport;
        _actionHandler = HandleAction;
        _textEditHandler = HandleTextEdit;
    }

    /// <summary>Gets whether native attachment is currently active.</summary>
    public bool IsAttached { get; private set; }

    /// <summary>Gets the result of the most recent transport operation.</summary>
    public bool LastOperationSucceeded { get; private set; } = true;

    /// <summary>Gets the current platform-neutral hierarchy snapshot.</summary>
    public AccessibilityTreeSnapshot? CurrentTree => _currentTree;

    /// <inheritdoc />
    public void UpdateTree(UiSemanticTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        if (_disposed)
        {
            LastOperationSucceeded = false;
            return;
        }

        LastOperationSucceeded = true;
        AccessibilityTreeSnapshot snapshot = ConvertTree(tree);
        if (!IsAttached)
        {
            IsAttached = _transport.Attach(snapshot, _actionHandler, _textEditHandler);
            LastOperationSucceeded = IsAttached;
            if (!IsAttached)
            {
                _currentTree = null;
                _elements.Clear();
                return;
            }
        }
        else
        {
            LastOperationSucceeded = _transport.UpdateTree(snapshot);
            if (!LastOperationSucceeded)
            {
                DetachTransport();
                return;
            }
        }

        PublishAnnouncements(tree);
        _currentTree = snapshot;
        SyncTextInputSession(tree);
    }

    /// <summary>Publishes an explicit announcement using the platform-neutral transport.</summary>
    public bool Announce(string text, PlatformAccessibilityPoliteness politeness = PlatformAccessibilityPoliteness.Polite)
    {
        ArgumentNullException.ThrowIfNull(text);
        LastOperationSucceeded = IsAttached &&
            _transport.Announce(new AccessibilityAnnouncement(text, politeness));
        return LastOperationSucceeded;
    }

    /// <summary>Detaches the transport and releases native callbacks.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DetachTransport();
        _elements.Clear();
        _previousLiveText.Clear();
        _currentTree = null;
    }

    private bool HandleAction(AccessibilityActionRequest request)
    {
        if (_disposed || !IsAttached || _currentTree is null ||
            request.TreeVersion != _currentTree.Version ||
            !TryMapAction(request.Action, out UiAccessibilityAction action))
        {
            return false;
        }

        UiSemanticTree current = _host.Semantics;
        if (current.Version != request.TreeVersion ||
            !_elements.TryGetValue(request.StableId, out UiElement? element))
        {
            return false;
        }

        bool succeeded = _host.PerformAccessibilityAction(element!, action, request.Value);
        if (succeeded)
        {
            ulong versionBeforeRefresh = _currentTree.Version;
            UiSemanticTree refreshed = _host.Semantics;
            if (refreshed.Version == versionBeforeRefresh &&
                action is UiAccessibilityAction.Focus or UiAccessibilityAction.SetValue)
            {
                SyncTextInputSession(refreshed);
            }
        }

        return succeeded;
    }

    private bool HandleTextEdit(AccessibilityTextEditEvent edit)
    {
        if (_disposed || !IsAttached || !Enum.IsDefined(edit.Kind) || _activeTextBox is null ||
            edit.StableId != _activeTextBox.SemanticIdentity ||
            _currentTree is null || edit.TreeVersion != _currentTree.Version)
        {
            return false;
        }

        UiSemanticTree current = _host.Semantics;
        if (current.Version != edit.TreeVersion ||
            !_elements.TryGetValue(edit.StableId, out UiElement? element) ||
            !ReferenceEquals(element, _activeTextBox) ||
            !ReferenceEquals(_host.FocusManager.FocusedElement, _activeTextBox) ||
            !_activeTextBox.Enabled || !_activeTextBox.Visible ||
            (_activeTextBox.AccessibleStates & UiAccessibilityState.ReadOnly) != 0)
        {
            return false;
        }

        if (!_activeTextBox.ApplyNativeEdit(in edit))
        {
            return false;
        }

        _ = _host.Semantics;
        return true;
    }

    private AccessibilityTreeSnapshot ConvertTree(UiSemanticTree tree)
    {
        _elements.Clear();
        AccessibilityNodeSnapshot? root = tree.Root is null ? null : ConvertNode(tree.Root);
        return new AccessibilityTreeSnapshot(tree.Version, root);
    }

    private AccessibilityNodeSnapshot ConvertNode(UiSemanticsNode node)
    {
        _elements[node.Identity] = node.Element;
        var children = new AccessibilityNodeSnapshot[node.Children.Count];
        for (int i = 0; i < children.Length; i++)
        {
            children[i] = ConvertNode(node.Children[i]);
        }

        return new AccessibilityNodeSnapshot(
            node.Identity,
            node.Id,
            MapRole(node.Role),
            node.Label,
            node.Value,
            MapStates(node.States),
            MapActions(node.Actions),
            new AccessibilityRect(node.Bounds.X, node.Bounds.Y, node.Bounds.Width, node.Bounds.Height),
            node.HeadingLevel,
            MapPoliteness(node.LivePoliteness),
            Array.AsReadOnly(children),
            MapFlowDirection(node.ResolvedFlowDirection));
    }

    private void PublishAnnouncements(UiSemanticTree tree)
    {
        var current = new Dictionary<Guid, LiveText>();
        CollectLiveText(tree.Root, current);
        if (_hasPublishedTree)
        {
            foreach (KeyValuePair<Guid, LiveText> entry in current)
            {
                if (!_previousLiveText.TryGetValue(entry.Key, out LiveText previous) || previous != entry.Value)
                {
                    if (entry.Value.Politeness != PlatformAccessibilityPoliteness.Off)
                    {
                        LastOperationSucceeded &= _transport.Announce(
                            new AccessibilityAnnouncement(entry.Value.Text, entry.Value.Politeness));
                    }
                }
            }
        }

        _previousLiveText.Clear();
        foreach (KeyValuePair<Guid, LiveText> entry in current)
        {
            _previousLiveText.Add(entry.Key, entry.Value);
        }

        _hasPublishedTree = true;
    }

    private static void CollectLiveText(UiSemanticsNode? node, Dictionary<Guid, LiveText> result)
    {
        if (node is null)
        {
            return;
        }

        if (node.LivePoliteness != UiLivePoliteness.Off)
        {
            result[node.Identity] = new LiveText(
                string.IsNullOrEmpty(node.Value) ? node.Label : node.Value,
                MapPoliteness(node.LivePoliteness));
        }

        for (int i = 0; i < node.Children.Count; i++)
        {
            CollectLiveText(node.Children[i], result);
        }
    }

    private void SyncTextInputSession(UiSemanticTree tree)
    {
        UiTextBox? focused = FindFocusedTextBox(tree.Root);
        if (!ReferenceEquals(focused, _activeTextBox))
        {
            if (_activeTextBox is not null)
            {
                _transport.EndTextInput(_activeTextBox.SemanticIdentity);
                _activeTextBox.IsNativeTextInputActive = false;
                _activeTextBox = null;
            }

            if (focused is not null)
            {
                bool began = _transport.BeginTextInput(CreateTextInputSnapshot(tree, focused));
                LastOperationSucceeded &= began;
                if (began)
                {
                    _activeTextBox = focused;
                    focused.IsNativeTextInputActive = true;
                }
            }
        }
        else if (focused is not null)
        {
            bool updated = _transport.UpdateTextInput(CreateTextInputSnapshot(tree, focused));
            LastOperationSucceeded &= updated;
            if (!updated)
            {
                _transport.EndTextInput(focused.SemanticIdentity);
                focused.IsNativeTextInputActive = false;
                _activeTextBox = null;
            }
        }
    }

    private static UiTextBox? FindFocusedTextBox(UiSemanticsNode? node)
    {
        if (node is null)
        {
            return null;
        }

        if (node.Element is UiTextBox textBox &&
            (node.States & UiAccessibilityState.Focused) != 0 &&
            (node.States & UiAccessibilityState.ReadOnly) == 0)
        {
            return textBox;
        }

        for (int i = 0; i < node.Children.Count; i++)
        {
            UiTextBox? found = FindFocusedTextBox(node.Children[i]);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static AccessibilityTextInputSnapshot CreateTextInputSnapshot(UiSemanticTree tree, UiTextBox textBox)
    {
        return new AccessibilityTextInputSnapshot(
            tree.Version,
            textBox.SemanticIdentity,
            textBox.Text,
            textBox.SelectionStart,
            textBox.SelectionLength,
            textBox.CompositionText,
            textBox.CompositionStart,
            textBox.CompositionLength,
            UiSurfaceHost.GetTextInputCaretBounds(textBox));
    }

    private static bool TryMapAction(PlatformAccessibilityAction action, out UiAccessibilityAction mapped)
    {
        mapped = action switch
        {
            PlatformAccessibilityAction.Invoke => UiAccessibilityAction.Invoke,
            PlatformAccessibilityAction.Focus => UiAccessibilityAction.Focus,
            PlatformAccessibilityAction.SetValue => UiAccessibilityAction.SetValue,
            _ => UiAccessibilityAction.None
        };
        return mapped != UiAccessibilityAction.None;
    }

    private static PlatformAccessibilityRole MapRole(UiAccessibleRole role) => role switch
    {
        UiAccessibleRole.Panel => PlatformAccessibilityRole.Panel,
        UiAccessibleRole.Text => PlatformAccessibilityRole.Text,
        UiAccessibleRole.Button => PlatformAccessibilityRole.Button,
        UiAccessibleRole.Slider => PlatformAccessibilityRole.Slider,
        UiAccessibleRole.Heading => PlatformAccessibilityRole.Heading,
        UiAccessibleRole.Link => PlatformAccessibilityRole.Link,
        UiAccessibleRole.LiveRegion => PlatformAccessibilityRole.LiveRegion,
        UiAccessibleRole.TextBox => PlatformAccessibilityRole.TextBox,
        _ => PlatformAccessibilityRole.None
    };

    private static PlatformAccessibilityAction MapActions(UiAccessibilityAction actions)
    {
        PlatformAccessibilityAction mapped = PlatformAccessibilityAction.None;
        if ((actions & UiAccessibilityAction.Invoke) != 0)
        {
            mapped |= PlatformAccessibilityAction.Invoke;
        }

        if ((actions & UiAccessibilityAction.Focus) != 0)
        {
            mapped |= PlatformAccessibilityAction.Focus;
        }

        if ((actions & UiAccessibilityAction.SetValue) != 0)
        {
            mapped |= PlatformAccessibilityAction.SetValue;
        }

        return mapped;
    }

    private static PlatformAccessibilityState MapStates(UiAccessibilityState states)
    {
        PlatformAccessibilityState mapped = PlatformAccessibilityState.None;
        if ((states & UiAccessibilityState.Disabled) != 0)
        {
            mapped |= PlatformAccessibilityState.Disabled;
        }

        if ((states & UiAccessibilityState.Focused) != 0)
        {
            mapped |= PlatformAccessibilityState.Focused;
        }

        if ((states & UiAccessibilityState.Hovered) != 0)
        {
            mapped |= PlatformAccessibilityState.Hovered;
        }

        if ((states & UiAccessibilityState.Pressed) != 0)
        {
            mapped |= PlatformAccessibilityState.Pressed;
        }

        if ((states & UiAccessibilityState.Selected) != 0)
        {
            mapped |= PlatformAccessibilityState.Selected;
        }

        if ((states & UiAccessibilityState.Checked) != 0)
        {
            mapped |= PlatformAccessibilityState.Checked;
        }

        if ((states & UiAccessibilityState.Expanded) != 0)
        {
            mapped |= PlatformAccessibilityState.Expanded;
        }

        if ((states & UiAccessibilityState.Collapsed) != 0)
        {
            mapped |= PlatformAccessibilityState.Collapsed;
        }

        if ((states & UiAccessibilityState.ReadOnly) != 0)
        {
            mapped |= PlatformAccessibilityState.ReadOnly;
        }

        if ((states & UiAccessibilityState.Required) != 0)
        {
            mapped |= PlatformAccessibilityState.Required;
        }

        if ((states & UiAccessibilityState.Invalid) != 0)
        {
            mapped |= PlatformAccessibilityState.Invalid;
        }

        if ((states & UiAccessibilityState.Busy) != 0)
        {
            mapped |= PlatformAccessibilityState.Busy;
        }

        return mapped;
    }

    private static PlatformAccessibilityPoliteness MapPoliteness(UiLivePoliteness politeness) => politeness switch
    {
        UiLivePoliteness.Polite => PlatformAccessibilityPoliteness.Polite,
        UiLivePoliteness.Assertive => PlatformAccessibilityPoliteness.Assertive,
        _ => PlatformAccessibilityPoliteness.Off
    };

    private static PlatformAccessibilityFlowDirection MapFlowDirection(FlowDirection direction) => direction switch
    {
        FlowDirection.LeftToRight => PlatformAccessibilityFlowDirection.LeftToRight,
        FlowDirection.RightToLeft => PlatformAccessibilityFlowDirection.RightToLeft,
        _ => PlatformAccessibilityFlowDirection.Unspecified
    };

    private void DetachTransport()
    {
        if (_activeTextBox is not null)
        {
            _transport.EndTextInput(_activeTextBox.SemanticIdentity);
            _activeTextBox.IsNativeTextInputActive = false;
            _activeTextBox = null;
        }

        if (IsAttached)
        {
            _transport.Detach();
            IsAttached = false;
        }

        _currentTree = null;
        _elements.Clear();
        _previousLiveText.Clear();
        _hasPublishedTree = false;
    }

    private readonly record struct LiveText(string Text, PlatformAccessibilityPoliteness Politeness);
}
