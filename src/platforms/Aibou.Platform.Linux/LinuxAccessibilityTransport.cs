using Aibou.Platform;

namespace Aibou.Platform.Linux;

internal sealed class LinuxAccessibilityTransport : IPlatformAccessibilityTransport, IDisposable
{
    private readonly ILinuxAtSpiHost _host;
    private readonly Func<AccessibilityRect, bool>? _startTextInput;
    private readonly Action<AccessibilityRect>? _updateTextInput;
    private readonly Action? _stopTextInput;
    private readonly bool _enabled;
    private Func<AccessibilityActionRequest, bool>? _actionHandler;
    private Func<AccessibilityTextEditEvent, bool>? _textEditHandler;
    private AccessibilityTreeSnapshot? _tree;
    private AccessibilityTextInputSnapshot? _textInput;
    private bool _disposed;

    internal LinuxAccessibilityTransport(
        bool enabled,
        ILinuxAtSpiHost host,
        Func<AccessibilityRect, bool>? startTextInput = null,
        Action<AccessibilityRect>? updateTextInput = null,
        Action? stopTextInput = null)
    {
        _enabled = enabled;
        _host = host;
        _startTextInput = startTextInput;
        _updateTextInput = updateTextInput;
        _stopTextInput = stopTextInput;
    }

    public bool Attach(
        AccessibilityTreeSnapshot tree,
        Func<AccessibilityActionRequest, bool> actionHandler,
        Func<AccessibilityTextEditEvent, bool> textEditHandler)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(actionHandler);
        ArgumentNullException.ThrowIfNull(textEditHandler);
        if (_disposed || !_enabled || _tree is not null || tree.Root is null)
        {
            return false;
        }

        if (!_host.TryAttach(tree, actionHandler, textEditHandler))
        {
            _host.Detach();
            return false;
        }

        _tree = tree;
        _actionHandler = actionHandler;
        _textEditHandler = textEditHandler;
        return true;
    }

    public bool UpdateTree(AccessibilityTreeSnapshot tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        if (_disposed || _tree is null || tree.Version < _tree.Version)
        {
            return false;
        }

        if (!_host.UpdateTree(tree))
        {
            return false;
        }

        _tree = tree;
        if (_textInput is AccessibilityTextInputSnapshot active &&
            !ContainsTextBox(tree.Root, active.StableId))
        {
            EndTextInput(active.StableId);
        }
        return true;
    }

    public bool Announce(AccessibilityAnnouncement announcement)
        => !_disposed && _tree is not null && !string.IsNullOrWhiteSpace(announcement.Text) &&
            _host.Announce(announcement);

    public bool BeginTextInput(AccessibilityTextInputSnapshot snapshot)
    {
        if (_disposed || _tree is null || _textInput is not null ||
            snapshot.TreeVersion != _tree.Version ||
            !ContainsTextBox(_tree.Root, snapshot.StableId) ||
            !IsValidTextInput(snapshot) ||
            _startTextInput is null ||
            !_startTextInput(snapshot.CaretBounds))
        {
            return false;
        }

        _textInput = snapshot;
        _host.SetTextInputSnapshot(snapshot);
        return true;
    }

    public bool UpdateTextInput(AccessibilityTextInputSnapshot snapshot)
    {
        if (_disposed || _tree is null || _textInput is null ||
            snapshot.StableId != _textInput.Value.StableId ||
            snapshot.TreeVersion != _tree.Version ||
            !ContainsTextBox(_tree.Root, snapshot.StableId) ||
            !IsValidTextInput(snapshot))
        {
            return false;
        }

        _textInput = snapshot;
        _host.SetTextInputSnapshot(snapshot);
        _updateTextInput?.Invoke(snapshot.CaretBounds);
        return true;
    }

    public void EndTextInput(Guid stableId)
    {
        if (_textInput is not AccessibilityTextInputSnapshot active || active.StableId != stableId)
        {
            return;
        }

        _textInput = null;
        _host.SetTextInputSnapshot(null);
        _stopTextInput?.Invoke();
    }

    public void Detach()
    {
        EndActiveTextInput();
        if (_tree is null)
        {
            return;
        }

        _host.Detach();
        _tree = null;
        _actionHandler = null;
        _textEditHandler = null;
    }

    internal void Pump() => _host.Pump();

    internal void OnTextInput(string text)
    {
        if (_textInput is not AccessibilityTextInputSnapshot active || _textEditHandler is null || text.Length == 0)
        {
            return;
        }

        int start = Math.Clamp(active.SelectionStart, 0, active.Text.Length);
        int length = Math.Clamp(active.SelectionLength, 0, active.Text.Length - start);
        string updatedText = string.Concat(active.Text.AsSpan(0, start), text, active.Text.AsSpan(start + length));
        int caret = start + text.Length;
        var edit = new AccessibilityTextEditEvent(
            active.TreeVersion,
            active.StableId,
            updatedText,
            caret,
            0,
            string.Empty,
            0,
            0,
            active.CompositionText.Length == 0 ? AccessibilityTextEditKind.Update : AccessibilityTextEditKind.Commit);
        if (_textEditHandler(edit))
        {
            _textInput = active with
            {
                Text = updatedText,
                SelectionStart = caret,
                SelectionLength = 0,
                CompositionText = string.Empty,
                CompositionStart = 0,
                CompositionLength = 0
            };
        }
    }

    internal void OnTextEditing(string compositionText, int compositionStart, int compositionLength)
    {
        if (_textInput is not AccessibilityTextInputSnapshot active || _textEditHandler is null)
        {
            return;
        }

        bool cancelled = compositionText.Length == 0 && active.CompositionText.Length != 0;
        int compositionCharacterCount = CountUnicodeScalars(compositionText);
        int safeCompositionStart = Math.Clamp(compositionStart, 0, compositionCharacterCount);
        int safeCompositionEnd = (int)Math.Clamp(
            (long)compositionStart + compositionLength,
            (long)safeCompositionStart,
            compositionCharacterCount);
        int start = Math.Clamp(
            GetUtf16Offset(compositionText, safeCompositionStart),
            0,
            active.Text.Length);
        int end = Math.Clamp(
            GetUtf16Offset(compositionText, safeCompositionEnd),
            start,
            active.Text.Length);
        int length = end - start;
        var edit = new AccessibilityTextEditEvent(
            active.TreeVersion,
            active.StableId,
            active.Text,
            active.SelectionStart,
            active.SelectionLength,
            compositionText,
            start,
            length,
            cancelled ? AccessibilityTextEditKind.CancelComposition : AccessibilityTextEditKind.Update);
        if (_textEditHandler(edit))
        {
            _textInput = active with
            {
                CompositionText = compositionText,
                CompositionStart = start,
                CompositionLength = length
            };
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Detach();
        _host.Dispose();
    }

    private void EndActiveTextInput()
    {
        if (_textInput is AccessibilityTextInputSnapshot active)
        {
            EndTextInput(active.StableId);
        }
    }

    private static bool IsValidTextInput(AccessibilityTextInputSnapshot snapshot)
        => snapshot.Text is not null &&
           snapshot.CompositionText is not null &&
           snapshot.SelectionStart >= 0 &&
           snapshot.SelectionLength >= 0 &&
           snapshot.SelectionStart <= snapshot.Text.Length &&
           snapshot.SelectionLength <= snapshot.Text.Length - snapshot.SelectionStart &&
           snapshot.CompositionStart >= 0 &&
           snapshot.CompositionLength >= 0 &&
           snapshot.CompositionStart <= snapshot.Text.Length &&
           snapshot.CompositionLength <= snapshot.Text.Length - snapshot.CompositionStart;

    private static int CountUnicodeScalars(string value)
    {
        int count = 0;
        for (int index = 0; index < value.Length; count++)
        {
            index += char.IsHighSurrogate(value[index]) &&
                index + 1 < value.Length &&
                char.IsLowSurrogate(value[index + 1])
                    ? 2
                    : 1;
        }
        return count;
    }

    private static int GetUtf16Offset(string value, int scalarOffset)
    {
        int index = 0;
        while (scalarOffset > 0 && index < value.Length)
        {
            index += char.IsHighSurrogate(value[index]) &&
                index + 1 < value.Length &&
                char.IsLowSurrogate(value[index + 1])
                    ? 2
                    : 1;
            scalarOffset--;
        }
        return index;
    }

    private static bool ContainsTextBox(AccessibilityNodeSnapshot? node, Guid stableId)
    {
        if (node is null)
        {
            return false;
        }

        if (node.StableId == stableId)
        {
            return node.Role == PlatformAccessibilityRole.TextBox;
        }

        for (int i = 0; i < node.Children.Count; i++)
        {
            if (ContainsTextBox(node.Children[i], stableId))
            {
                return true;
            }
        }

        return false;
    }
}
