using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Diagnostics.CodeAnalysis;
using Aibou.Platform;

namespace Aibou.Platform.Windows;

internal sealed unsafe class WindowsAccessibilityTransport : IPlatformAccessibilityTransport
{
    private readonly Win32Window? _window;
    private AccessibilityTreeSnapshot? _tree;
    private Func<AccessibilityActionRequest, bool>? _actionHandler;
    private Func<AccessibilityTextEditEvent, bool>? _textEditHandler;
    private AccessibilityTextInputSnapshot? _textInput;
    private bool _attached;
    private bool _disposed;

    internal WindowsAccessibilityTransport(IWindow window)
    {
        _window = window as Win32Window;
        if (_window is not null)
        {
            _window.AccessibilityTransport = this;
        }
    }

    internal nint NativeHandle => _window?.NativeHandle ?? nint.Zero;
    internal float DpiScale => _window?.DpiScale ?? 1;
    internal ulong TreeVersion => Volatile.Read(ref _tree)?.Version ?? 0;
    internal bool IsAttached => Volatile.Read(ref _attached);

    public bool Attach(
        AccessibilityTreeSnapshot tree,
        Func<AccessibilityActionRequest, bool> actionHandler,
        Func<AccessibilityTextEditEvent, bool> textEditHandler)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(actionHandler);
        ArgumentNullException.ThrowIfNull(textEditHandler);
        if (_disposed || NativeHandle == nint.Zero || !OperatingSystem.IsWindows() ||
            tree.Root is null || IsAttached)
        {
            return false;
        }

        _tree = tree;
        _actionHandler = actionHandler;
        _textEditHandler = textEditHandler;
        Volatile.Write(ref _attached, true);
        return true;
    }

    public bool UpdateTree(AccessibilityTreeSnapshot tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        if (!IsAttached || _disposed || tree.Version <= TreeVersion || tree.Root is null)
        {
            return false;
        }

        Volatile.Write(ref _tree, tree);
        return true;
    }

    public bool Announce(AccessibilityAnnouncement announcement)
    {
        if (!IsAttached || _disposed || string.IsNullOrWhiteSpace(announcement.Text) ||
            announcement.Politeness == PlatformAccessibilityPoliteness.Off)
        {
            return false;
        }

        return _window!.InvokeOnUiThread(() =>
        {
            AccessibilityTreeSnapshot? tree = Volatile.Read(ref _tree);
            if (!IsAttached || tree?.Root is null)
            {
                return false;
            }

            var provider = new WindowsUiaNodeProvider(this, tree.Root, tree.Version);
            nint rawProvider = (nint)ComInterfaceMarshaller<IRawElementProviderSimple>.ConvertToUnmanaged(provider);
            nint displayString = nint.Zero;
            nint activityId = nint.Zero;
            try
            {
                displayString = Marshal.StringToBSTR(announcement.Text);
                activityId = Marshal.StringToBSTR(string.Empty);
                int processing = announcement.Politeness == PlatformAccessibilityPoliteness.Assertive
                    ? WindowsUiaNative.NotificationProcessingImportantMostRecent
                    : 0;
                try
                {
                    return WindowsUiaNative.RaiseNotificationEvent(
                        rawProvider,
                        WindowsUiaNative.NotificationKindOther,
                        processing,
                        displayString,
                        activityId) >= 0;
                }
                catch (Exception exception) when (
                    exception is DllNotFoundException or EntryPointNotFoundException or COMException)
                {
                    return false;
                }
            }
            finally
            {
                if (displayString != nint.Zero)
                {
                    Marshal.FreeBSTR(displayString);
                }

                if (activityId != nint.Zero)
                {
                    Marshal.FreeBSTR(activityId);
                }

                ComInterfaceMarshaller<IRawElementProviderSimple>.Free((void*)rawProvider);
            }
        });
    }

    public bool BeginTextInput(AccessibilityTextInputSnapshot snapshot)
    {
        if (!IsAttached || _disposed || _textInput is not null ||
            !IsCurrentEditableNode(snapshot.TreeVersion, snapshot.StableId) ||
            !IsValidTextRange(snapshot.Text, snapshot.SelectionStart, snapshot.SelectionLength) ||
            !IsValidTextRange(snapshot.Text, snapshot.CompositionStart, snapshot.CompositionLength))
        {
            EndActiveTextInput();
            return false;
        }

        _textInput = snapshot;
        UpdateNativeImeCaret(snapshot.CaretBounds);
        return true;
    }

    public bool UpdateTextInput(AccessibilityTextInputSnapshot snapshot)
    {
        if (!IsAttached || _disposed || _textInput is not { } current ||
            !IsValidTextRange(snapshot.Text, snapshot.SelectionStart, snapshot.SelectionLength) ||
            !IsValidTextRange(snapshot.Text, snapshot.CompositionStart, snapshot.CompositionLength) ||
            current.StableId != snapshot.StableId ||
            !IsCurrentEditableNode(snapshot.TreeVersion, snapshot.StableId))
        {
            return false;
        }

        _textInput = snapshot;
        UpdateNativeImeCaret(snapshot.CaretBounds);
        return true;
    }

    public void EndTextInput(Guid stableId)
    {
        if (_textInput is { } current && current.StableId == stableId)
        {
            _window?.InvokeOnUiThread(() =>
            {
                _window.EndImeSession();
                return true;
            });
            _textInput = null;
        }
    }

    public void Detach()
    {
        if (_textInput is not null)
        {
            _window?.InvokeOnUiThread(() =>
            {
                _window.EndImeSession();
                return true;
            });
        }

        Volatile.Write(ref _attached, false);
        _tree = null;
        _textInput = null;
        _actionHandler = null;
        _textEditHandler = null;
    }

    internal nint HandleGetObject(nuint wParam, nint lParam)
    {
        AccessibilityTreeSnapshot? tree = Volatile.Read(ref _tree);
        if (!IsAttached || _disposed || lParam != WindowsUiaNative.UiaRootObjectId ||
            NativeHandle == nint.Zero || tree?.Root is not { } root)
        {
            return nint.Zero;
        }

        var provider = new WindowsUiaNodeProvider(this, root, tree.Version);
        nint rawProvider = (nint)ComInterfaceMarshaller<IRawElementProviderSimple>.ConvertToUnmanaged(provider);
        try
        {
            return WindowsUiaNative.ReturnRawElementProvider(
                NativeHandle,
                wParam,
                lParam,
                rawProvider);
        }
        catch (Exception exception) when (
            exception is DllNotFoundException or EntryPointNotFoundException or COMException)
        {
            return nint.Zero;
        }
        finally
        {
            ComInterfaceMarshaller<IRawElementProviderSimple>.Free((void*)rawProvider);
        }
    }

    internal bool PerformAction(
        AccessibilityNodeSnapshot node,
        ulong treeVersion,
        PlatformAccessibilityAction action,
        string? value)
    {
        Func<AccessibilityActionRequest, bool>? handler = _actionHandler;
        if (!IsAttached || _disposed || handler is null)
        {
            return false;
        }

        ulong version = treeVersion;
        if (!IsCurrentNode(version, node.StableId))
        {
            return false;
        }

        return _window!.InvokeOnUiThread(() =>
        {
            if (!IsAttached || _disposed || TreeVersion != version ||
                !IsCurrentNode(version, node.StableId) ||
                (_actionHandler is not { } currentHandler))
            {
                return false;
            }

            return currentHandler(new AccessibilityActionRequest(version, node.StableId, action, value));
        });
    }

    internal void FocusWindow()
    {
        if (NativeHandle != nint.Zero)
        {
            _window?.InvokeOnUiThread(() =>
            {
                _ = WindowsUiaNative.SetFocus(NativeHandle);
                return true;
            });
        }
    }

    internal void NotifyFocusChanged()
    {
        if (NativeHandle != nint.Zero)
        {
            WindowsUiaNative.NotifyWinEvent(
                WindowsUiaNative.EventObjectFocus,
                NativeHandle,
                WindowsUiaNative.ObjIdClient,
                WindowsUiaNative.ChildIdSelf);
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Exceptions must not cross the Win32 input procedure.")]
    internal bool HandleImeComposition(string composition, bool committed)
    {
        if (!IsAttached || _disposed || _textInput is not { } session ||
            _textEditHandler is not { } handler)
        {
            return false;
        }

        int replaceStart = Math.Clamp(
            session.CompositionLength > 0 ? session.CompositionStart : session.SelectionStart,
            0,
            session.Text.Length);
        int replaceLength = Math.Clamp(
            session.CompositionLength > 0 ? session.CompositionLength : session.SelectionLength,
            0,
            session.Text.Length - replaceStart);
        string text = committed
            ? string.Concat(
                session.Text.AsSpan(0, replaceStart),
                composition.AsSpan(),
                session.Text.AsSpan(replaceStart + replaceLength))
            : session.Text;
        int compositionStart = replaceStart;
        var edit = new AccessibilityTextEditEvent(
            session.TreeVersion,
            session.StableId,
            text,
            committed ? replaceStart + composition.Length : session.SelectionStart,
            committed ? 0 : session.SelectionLength,
            committed ? string.Empty : composition,
            compositionStart,
            committed ? 0 : composition.Length,
            committed ? AccessibilityTextEditKind.Commit : AccessibilityTextEditKind.Update);
        try
        {
            bool succeeded = handler(edit);
            if (succeeded)
            {
                _textInput = session with
                {
                    Text = text,
                    SelectionStart = edit.SelectionStart,
                    SelectionLength = edit.SelectionLength,
                    CompositionText = edit.CompositionText,
                    CompositionStart = edit.CompositionStart,
                    CompositionLength = edit.CompositionLength
                };
            }

            return succeeded;
        }
        catch
        {
            return false;
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Exceptions must not cross the Win32 input procedure.")]
    internal bool HandleImeCancelled()
    {
        if (!IsAttached || _disposed || _textInput is not { } session ||
            _textEditHandler is not { } handler)
        {
            return false;
        }

        var edit = new AccessibilityTextEditEvent(
            session.TreeVersion,
            session.StableId,
            session.Text,
            session.SelectionStart,
            session.SelectionLength,
            string.Empty,
            session.SelectionStart,
            0,
            AccessibilityTextEditKind.CancelComposition);
        try
        {
            bool succeeded = handler(edit);
            if (succeeded)
            {
                _textInput = session with { CompositionText = string.Empty, CompositionLength = 0 };
            }

            return succeeded;
        }
        catch
        {
            return false;
        }
    }

    internal void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Detach();
        _disposed = true;
        if (_window is not null && ReferenceEquals(_window.AccessibilityTransport, this))
        {
            _window.AccessibilityTransport = null;
        }
    }

    private bool IsCurrentNode(ulong version, Guid identity)
    {
        AccessibilityTreeSnapshot? tree = Volatile.Read(ref _tree);
        return tree is not null && tree.Version == version && Contains(tree.Root, identity);
    }

    private bool IsCurrentEditableNode(ulong version, Guid identity)
    {
        AccessibilityTreeSnapshot? tree = Volatile.Read(ref _tree);
        AccessibilityNodeSnapshot? node = tree?.Version == version
            ? FindNode(tree.Root, identity)
            : null;
        return node is { Role: PlatformAccessibilityRole.TextBox } &&
            (node.States & (PlatformAccessibilityState.Disabled | PlatformAccessibilityState.ReadOnly)) == 0;
    }

    private static AccessibilityNodeSnapshot? FindNode(AccessibilityNodeSnapshot? node, Guid identity)
    {
        if (node is null)
        {
            return null;
        }

        if (node.StableId == identity)
        {
            return node;
        }

        for (int i = 0; i < node.Children.Count; i++)
        {
            AccessibilityNodeSnapshot? found = FindNode(node.Children[i], identity);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private void UpdateNativeImeCaret(AccessibilityRect caretBounds)
    {
        _window?.InvokeOnUiThread(() =>
        {
            _window.UpdateImeCaret(caretBounds);
            return true;
        });
    }

    private static bool IsValidTextRange(string text, int start, int length)
        => text is not null && start >= 0 && length >= 0 && start <= text.Length && length <= text.Length - start;

    private void EndActiveTextInput()
    {
        if (_textInput is { } active)
        {
            EndTextInput(active.StableId);
        }
    }

    private static bool Contains(AccessibilityNodeSnapshot? node, Guid identity)
    {
        if (node is null)
        {
            return false;
        }

        if (node.StableId == identity)
        {
            return true;
        }

        for (int i = 0; i < node.Children.Count; i++)
        {
            if (Contains(node.Children[i], identity))
            {
                return true;
            }
        }

        return false;
    }
}
