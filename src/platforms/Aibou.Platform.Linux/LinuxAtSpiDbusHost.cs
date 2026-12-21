using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Diagnostics.CodeAnalysis;
using Aibou.Platform;
using MessageIter = Aibou.Platform.Linux.AtSpiDbusNative.MessageIter;

namespace Aibou.Platform.Linux;

[SuppressMessage("Usage", "CA2216", Justification = "The owning Linux platform subsystem deterministically disposes this native host.")]
internal sealed unsafe class LinuxAtSpiDbusHost : ILinuxAtSpiHost
{
    private const int MessageMethodCall = 1;
    private const int MessageMethodReturn = 2;
    private const int HandlerHandled = 0;
    private const int HandlerNotYetHandled = 1;
    private const byte TypeBoolean = (byte)'b';
    private const byte TypeInt32 = (byte)'i';
    private const byte TypeUInt32 = (byte)'u';
    private const byte TypeDouble = (byte)'d';
    private const byte TypeString = (byte)'s';
    private const byte TypeObjectPath = (byte)'o';
    private const byte TypeVariant = (byte)'v';
    private const byte TypeArray = (byte)'a';
    private const byte TypeStruct = (byte)'r';
    private const byte TypeDictEntry = (byte)'e';
    private const string RootPath = "/org/a11y/atspi/accessible/root";
    private const string NullPath = "/org/a11y/atspi/null";
    private const string AccessibleInterface = "org.a11y.atspi.Accessible";
    private const string ApplicationInterface = "org.a11y.atspi.Application";
    private const string ComponentInterface = "org.a11y.atspi.Component";
    private const string ActionInterface = "org.a11y.atspi.Action";
    private const string TextInterface = "org.a11y.atspi.Text";
    private const string EditableTextInterface = "org.a11y.atspi.EditableText";
    private const string ValueInterface = "org.a11y.atspi.Value";
    private const string EventInterface = "org.a11y.atspi.Event.Object";
    private const string RegistryName = "org.a11y.atspi.Registry";
    private readonly Dictionary<Guid, LinuxAccessibleNode> _nodes = [];
    private readonly GCHandle _selfHandle;
    private nint _connection;
    private string _uniqueName = string.Empty;
    private ObjectReference _desktopParent;
    private Func<AccessibilityActionRequest, bool>? _actionHandler;
    private Func<AccessibilityTextEditEvent, bool>? _textEditHandler;
    private AccessibilityTreeSnapshot? _tree;
    private AccessibilityTextInputSnapshot? _textInput;
    private int _applicationId;
    private bool _disposed;
    private bool _filterRegistered;

    internal string UniqueBusName => _uniqueName;

    internal LinuxAtSpiDbusHost()
    {
        _selfHandle = GCHandle.Alloc(this);
    }

    public bool TryAttach(
        AccessibilityTreeSnapshot tree,
        Func<AccessibilityActionRequest, bool> actionHandler,
        Func<AccessibilityTextEditEvent, bool> textEditHandler)
    {
        if (_disposed || _connection != nint.Zero || !OperatingSystem.IsLinux() || tree.Root is null)
        {
            return false;
        }

        try
        {
            if (!TryConnect())
            {
                Disconnect();
                return false;
            }

            _actionHandler = actionHandler;
            _textEditHandler = textEditHandler;
            ReplaceTree(tree);
            if (!EmbedApplication())
            {
                Disconnect();
                return false;
            }

            _tree = tree;
            return true;
        }
        catch (Exception exception) when (IsNativeFailure(exception))
        {
            Disconnect();
            return false;
        }
    }

    public bool UpdateTree(AccessibilityTreeSnapshot tree)
    {
        if (_disposed || _connection == nint.Zero || tree.Root is null ||
            (_tree is not null && tree.Version < _tree.Version))
        {
            return false;
        }

        AccessibilityTreeSnapshot? previous = _tree;
        ReplaceTree(tree);
        _tree = tree;
        if (previous?.Root is AccessibilityNodeSnapshot oldRoot && tree.Root is AccessibilityNodeSnapshot newRoot)
        {
            PublishTreeEvents(oldRoot, newRoot);
        }
        return true;
    }

    public bool Announce(AccessibilityAnnouncement announcement)
    {
        if (_connection == nint.Zero || string.IsNullOrWhiteSpace(announcement.Text))
        {
            return false;
        }
        if (announcement.Politeness == PlatformAccessibilityPoliteness.Off)
        {
            return true;
        }

        nint signal = NewSignal(RootPath, EventInterface, "Announcement");
        if (signal == nint.Zero)
        {
            return false;
        }

        try
        {
            MessageIter iter = default;
            AtSpiDbusNative.dbus_message_iter_init_append(signal, &iter);
            AppendString(&iter, "announcement");
            AppendInt32(&iter, announcement.Politeness == PlatformAccessibilityPoliteness.Assertive ? 2 : 1);
            AppendInt32(&iter, 0);
            if (!OpenContainer(&iter, TypeVariant, "s", out MessageIter variant))
            {
                return false;
            }
            AppendString(&variant, announcement.Text);
            AtSpiDbusNative.dbus_message_iter_close_container(signal, &iter, &variant);
            AppendEmptyProperties(&iter);
            return Send(signal);
        }
        finally
        {
            AtSpiDbusNative.dbus_message_unref(signal);
        }
    }

    public void Detach()
    {
        _tree = null;
        _textInput = null;
        _actionHandler = null;
        _textEditHandler = null;
        _nodes.Clear();
        Disconnect();
    }

    public void Pump()
    {
        if (_connection != nint.Zero && !_disposed)
        {
            if (AtSpiDbusNative.dbus_connection_read_write_dispatch(_connection, 0) == 0)
            {
                Disconnect();
            }
        }
    }

    public void SetTextInputSnapshot(AccessibilityTextInputSnapshot? snapshot) => _textInput = snapshot;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Detach();
        if (_selfHandle.IsAllocated)
        {
            _selfHandle.Free();
        }
    }

    private bool TryConnect()
    {
        AtSpiDbusNative.Error error = default;
        AtSpiDbusNative.dbus_error_init(&error);
        nint session = AtSpiDbusNative.dbus_bus_get_private(0, &error);
        if (session == nint.Zero || AtSpiDbusNative.dbus_error_is_set(&error) != 0)
        {
            AtSpiDbusNative.dbus_error_free(&error);
            return false;
        }

        bool requiresRegistration = false;
        string? address = TryGetAccessibilityBusAddress(session);
        if (!string.IsNullOrEmpty(address))
        {
            byte[] addressBytes = Utf8(address);
            fixed (byte* addressPointer = addressBytes)
            {
                _connection = AtSpiDbusNative.dbus_connection_open_private(addressPointer, &error);
            }
            requiresRegistration = _connection != nint.Zero;
        }

        if (_connection == nint.Zero)
        {
            AtSpiDbusNative.dbus_error_free(&error);
            _connection = session;
            session = nint.Zero;
        }

        if (session != nint.Zero)
        {
            AtSpiDbusNative.dbus_connection_close(session);
            AtSpiDbusNative.dbus_connection_unref(session);
        }
        AtSpiDbusNative.dbus_error_init(&error);
        AtSpiDbusNative.dbus_connection_set_exit_on_disconnect(_connection, 0);
        if ((requiresRegistration && AtSpiDbusNative.dbus_bus_register(_connection, &error) == 0) ||
            AtSpiDbusNative.dbus_error_is_set(&error) != 0)
        {
            AtSpiDbusNative.dbus_error_free(&error);
            return false;
        }

        int pid = Environment.ProcessId;
        string busName = $"org.aibou.Aibou_{pid}_{Guid.NewGuid():N}";
        if (!CallRequestName(busName, &error))
        {
            AtSpiDbusNative.dbus_error_free(&error);
            return false;
        }
        AtSpiDbusNative.dbus_error_free(&error);

        byte* uniqueName = AtSpiDbusNative.dbus_bus_get_unique_name(_connection);
        _uniqueName = Marshal.PtrToStringUTF8((nint)uniqueName) ?? string.Empty;
        if (string.IsNullOrEmpty(_uniqueName) || !_uniqueName.StartsWith(':', StringComparison.Ordinal))
        {
            return false;
        }
        if (AtSpiDbusNative.dbus_connection_add_filter(
                _connection,
                (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, int>)&FilterMessage,
                GCHandle.ToIntPtr(_selfHandle),
                nint.Zero) == 0)
        {
            return false;
        }
        _filterRegistered = true;

        return true;
    }

    private static string? TryGetAccessibilityBusAddress(nint session)
    {
        nint request = NewMethodCall("org.a11y.Bus", "/org/a11y/bus", "org.a11y.Bus", "GetAddress");
        if (request == nint.Zero)
        {
            return null;
        }

        try
        {
            AtSpiDbusNative.Error error = default;
            AtSpiDbusNative.dbus_error_init(&error);
            nint reply = AtSpiDbusNative.dbus_connection_send_with_reply_and_block(session, request, 3000, &error);
            AtSpiDbusNative.dbus_error_free(&error);
            if (reply == nint.Zero)
            {
                return null;
            }
            try
            {
                MessageIter iter = default;
                if (AtSpiDbusNative.dbus_message_iter_init(reply, &iter) == 0 ||
                    AtSpiDbusNative.dbus_message_iter_get_arg_type(&iter) != TypeString)
                {
                    return null;
                }
                byte* address = null;
                AtSpiDbusNative.dbus_message_iter_get_basic(&iter, &address);
                return Marshal.PtrToStringUTF8((nint)address);
            }
            finally
            {
                AtSpiDbusNative.dbus_message_unref(reply);
            }
        }
        finally
        {
            AtSpiDbusNative.dbus_message_unref(request);
        }
    }

    private bool CallRequestName(string name, AtSpiDbusNative.Error* error)
    {
        byte[] bytes = Utf8(name);
        fixed (byte* namePointer = bytes)
        {
            int result = AtSpiDbusNative.dbus_bus_request_name(_connection, namePointer, 0, error);
            return result is 1 or 4;
        }
    }

    private bool EmbedApplication()
    {
        nint call = NewMethodCall(RegistryName, RootPath, "org.a11y.atspi.Socket", "Embed");
        if (call == nint.Zero)
        {
            return false;
        }

        try
        {
            MessageIter iter = default;
            AtSpiDbusNative.dbus_message_iter_init_append(call, &iter);
            AppendObjectReference(&iter, RootPath);

            AtSpiDbusNative.Error error = default;
            AtSpiDbusNative.dbus_error_init(&error);
            nint reply = AtSpiDbusNative.dbus_connection_send_with_reply_and_block(_connection, call, 3000, &error);
            bool succeeded = reply != nint.Zero &&
                AtSpiDbusNative.dbus_message_get_type(reply) == MessageMethodReturn &&
                TryReadObjectReference(reply, out _desktopParent) &&
                !string.IsNullOrEmpty(_desktopParent.BusName) &&
                !string.IsNullOrEmpty(_desktopParent.Path);
            if (reply != nint.Zero)
            {
                AtSpiDbusNative.dbus_message_unref(reply);
            }
            AtSpiDbusNative.dbus_error_free(&error);
            return succeeded;
        }
        finally
        {
            AtSpiDbusNative.dbus_message_unref(call);
        }
    }

    private void ReplaceTree(AccessibilityTreeSnapshot tree)
    {
        _nodes.Clear();
        if (tree.Root is not null)
        {
            AddNode(tree.Root, Guid.Empty);
        }
    }

    private void AddNode(AccessibilityNodeSnapshot node, Guid parent)
    {
        _nodes[node.StableId] = new LinuxAccessibleNode(node, parent);
        for (int i = 0; i < node.Children.Count; i++)
        {
            AddNode(node.Children[i], node.StableId);
        }
    }

    private void EmitPropertyChange(Guid id, string name, object value)
    {
        nint signal = NewSignal(GetPath(id), EventInterface, "PropertyChange");
        if (signal == nint.Zero)
        {
            return;
        }
        try
        {
            MessageIter iter = default;
            AtSpiDbusNative.dbus_message_iter_init_append(signal, &iter);
            AppendString(&iter, name);
            AppendInt32(&iter, 0);
            AppendInt32(&iter, 0);
            byte type = value switch
            {
                int => TypeInt32,
                _ => TypeString
            };
            string signature = type == TypeInt32 ? "i" : "s";
            if (!OpenContainer(&iter, TypeVariant, signature, out MessageIter variant))
            {
                return;
            }
            if (value is int intValue)
            {
                AppendInt32(&variant, intValue);
            }
            else
            {
                AppendString(&variant, (string)value);
            }
            AtSpiDbusNative.dbus_message_iter_close_container(signal, &iter, &variant);
            AppendEmptyProperties(&iter);
            Send(signal);
        }
        finally
        {
            AtSpiDbusNative.dbus_message_unref(signal);
        }
    }

    [SuppressMessage("Usage", "CA1031", Justification = "D-Bus callbacks must not allow managed exceptions to cross the native callback boundary.")]
    private bool Dispatch(nint message)
    {
        if (AtSpiDbusNative.dbus_message_get_type(message) != MessageMethodCall)
        {
            return false;
        }

        string path = ReadNativeString(AtSpiDbusNative.dbus_message_get_path(message));
        if (!TryResolveNode(path, out LinuxAccessibleNode? node))
        {
            return false;
        }

        string iface = ReadNativeString(AtSpiDbusNative.dbus_message_get_interface(message));
        string method = ReadNativeString(AtSpiDbusNative.dbus_message_get_member(message));
        nint reply = nint.Zero;
        try
        {
            reply = DispatchMethod(message, path, iface, method, node!);
            if (reply == nint.Zero)
            {
                reply = NewError(message, "org.freedesktop.DBus.Error.UnknownMethod", $"Unsupported AT-SPI method {iface}.{method}.");
            }
            if (reply != nint.Zero)
            {
                Send(reply);
            }
        }
        catch
        {
            reply = NewError(message, "org.freedesktop.DBus.Error.Failed", "The accessibility request could not be completed.");
            if (reply != nint.Zero)
            {
                Send(reply);
            }
        }
        finally
        {
            if (reply != nint.Zero)
            {
                AtSpiDbusNative.dbus_message_unref(reply);
            }
        }
        return true;
    }

    private nint DispatchMethod(nint message, string path, string iface, string method, LinuxAccessibleNode node)
    {
        if (iface == "org.freedesktop.DBus.Introspectable" && method == "Introspect")
        {
            return ReplyString(message, IntrospectionXml);
        }
        if (iface == "org.freedesktop.DBus.Properties" && method == "Set")
        {
            if (ReadString(message, 0) == ApplicationInterface && ReadString(message, 1) == "Id" &&
                _tree?.Root?.StableId == node.Snapshot.StableId)
            {
                _applicationId = ReadNestedInt32(message, 2);
                return NewMethodReturn(message);
            }
            return nint.Zero;
        }
        if (iface == "org.freedesktop.DBus.Properties" && method == "Get")
        {
            string propertyInterface = ReadString(message, 0);
            string property = ReadString(message, 1);
            if (propertyInterface == ActionInterface && property == "NActions")
            {
                return ReplyVariantInt32(message, GetActionCount(node.Snapshot.Actions));
            }
            if (propertyInterface == AccessibleInterface)
            {
                if (property == "version")
                {
                    return ReplyVariantUInt32(message, 1);
                }
                return property switch
                {
                    "Name" => ReplyVariantString(message, node.Snapshot.Label),
                    "Description" => ReplyVariantString(message, string.Empty),
                    "ChildCount" => ReplyVariantInt32(message, node.Snapshot.Children.Count),
                    "Parent" => ReplyVariantObjectReference(message, GetParentReference(node)),
                    "Locale" => ReplyVariantString(message, GetLocale()),
                    "AccessibleId" => ReplyVariantString(message, node.Snapshot.Id),
                    "HelpText" => ReplyVariantString(message, string.Empty),
                    _ => nint.Zero
                };
            }
            if (propertyInterface == ApplicationInterface &&
                _tree?.Root?.StableId == node.Snapshot.StableId)
            {
                if (property == "version")
                {
                    return ReplyVariantUInt32(message, 1);
                }
                return property switch
                {
                    "ToolkitName" => ReplyVariantString(message, "Aibou"),
                    "Version" => ReplyVariantString(message, "0.1.0"),
                    "AtspiVersion" => ReplyVariantString(message, "2.0"),
                    "Id" => ReplyVariantInt32(message, _applicationId),
                    _ => nint.Zero
                };
            }
            if (property == "version")
            {
                uint? version = propertyInterface switch
                {
                    ComponentInterface => 1,
                    ActionInterface => 1,
                    TextInterface when node.Snapshot.Role == PlatformAccessibilityRole.TextBox => 1,
                    EditableTextInterface when node.Snapshot.Role == PlatformAccessibilityRole.TextBox => 1,
                    ValueInterface when node.Snapshot.Role == PlatformAccessibilityRole.Slider => 1,
                    _ => null
                };
                return version is uint value ? ReplyVariantUInt32(message, value) : nint.Zero;
            }
            if (propertyInterface == TextInterface && node.Snapshot.Role == PlatformAccessibilityRole.TextBox)
            {
                return property switch
                {
                    "CharacterCount" => ReplyVariantInt32(message, GetCharacterCount(GetTextValue(node.Snapshot))),
                    "CaretOffset" => ReplyVariantInt32(message, GetCaretOffset(node.Snapshot.StableId)),
                    _ => nint.Zero
                };
            }
            return nint.Zero;
        }
        if (iface == ApplicationInterface && method == "GetLocale")
        {
            return ReplyString(message, GetLocale());
        }
        if (iface == ApplicationInterface && method == "GetApplicationBusAddress")
        {
            // Only a private peer server belongs here. Keep clients on the shared accessibility bus.
            return ReplyString(message, string.Empty);
        }

        if (iface == AccessibleInterface)
        {
            return method switch
            {
                "GetName" => ReplyString(message, node.Snapshot.Label),
                "GetDescription" => ReplyString(message, string.Empty),
                "GetRole" => ReplyUInt32(message, LinuxAtSpiProtocol.GetRole(node.Snapshot.Role)),
                "GetRoleName" => ReplyString(message, GetRoleName(node.Snapshot.Role)),
                "GetChildCount" => ReplyInt32(message, node.Snapshot.Children.Count),
                "GetChildAtIndex" => ReplyObjectReference(message, GetChild(node, ReadInt32(message))),
                "GetChildren" => ReplyChildren(message, node),
                "GetIndexInParent" => ReplyInt32(message, GetIndexInParent(node)),
                "GetParent" => ReplyObjectReference(message, GetParentReference(node)),
                "GetState" => ReplyState(message, node.Snapshot),
                "GetAttributes" => ReplyEmptyArray(message, "{ss}"),
                "GetApplication" => ReplyObjectReference(message, RootPath),
                "GetInterfaces" => ReplyStringArray(message, GetInterfaces(node.Snapshot)),
                "GetRelationSet" => ReplyEmptyArray(message, "(ua(so))"),
                _ => nint.Zero
            };
        }

        if (iface == ComponentInterface)
        {
            return method switch
            {
                "GetExtents" => ReplyRectangle(message, node.Snapshot.Bounds),
                "GetPosition" => ReplyPosition(message, node.Snapshot.Bounds),
                "GetSize" => ReplySize(message, node.Snapshot.Bounds),
                "GetLayer" => ReplyUInt32(message, 3),
                "GetMDIZOrder" => ReplyInt16(message, 0),
                "GetAlpha" => ReplyDouble(message, 1),
                "GrabFocus" => ReplyBoolean(message, InvokeAction(node, PlatformAccessibilityAction.Focus)),
                "Contains" => ReplyBoolean(message, Contains(node.Snapshot.Bounds, ReadInt32(message), ReadInt32(message, 1))),
                "GetAccessibleAtPoint" => ReplyObjectReference(message, FindAccessibleAtPoint(node, ReadInt32(message), ReadInt32(message, 1))),
                _ => nint.Zero
            };
        }

        if (iface == ActionInterface)
        {
            return method switch
            {
                "GetNActions" => ReplyInt32(message, GetActionCount(node.Snapshot.Actions)),
                "GetActions" => ReplyActionArray(message, node.Snapshot.Actions),
                "GetName" or "GetLocalizedName" or "GetDescription" => ReplyString(message,
                    GetIndexedAction(node.Snapshot.Actions, ReadInt32(message)) switch
                    {
                        PlatformAccessibilityAction.Invoke => "activate",
                        PlatformAccessibilityAction.Focus => "focus",
                        _ => string.Empty
                    }),
                "GetKeyBinding" => ReplyString(message, string.Empty),
                "DoAction" => ReplyBoolean(message, InvokeIndexedAction(node, ReadInt32(message))),
                _ => nint.Zero
            };
        }

        if (iface == TextInterface)
        {
            return method switch
            {
                "GetText" => ReplyString(message, GetText(node.Snapshot, ReadInt32(message), ReadInt32(message, 1))),
                "GetCharacterCount" => ReplyInt32(message, GetCharacterCount(GetTextValue(node.Snapshot))),
                "GetCaretOffset" => ReplyInt32(message, GetCaretOffset(node.Snapshot.StableId)),
                "GetTextAtOffset" => ReplyTextAtOffset(message, node.Snapshot),
                "SetCaretOffset" => ReplyBoolean(message, SetCaretOffset(node.Snapshot, ReadInt32(message))),
                "GetStringAtOffset" => ReplyTextAtOffset(message, node.Snapshot),
                "GetCharacterAtOffset" => ReplyInt32(message, GetCharacterAtOffset(node.Snapshot, ReadInt32(message))),
                "GetNSelections" => ReplyInt32(message, GetSelectionCount(node.Snapshot.StableId)),
                "GetSelection" => ReplySelection(message, node.Snapshot.StableId, ReadInt32(message)),
                "SetSelection" => ReplyBoolean(message, SetSelection(node.Snapshot, ReadInt32(message), ReadInt32(message, 1), ReadInt32(message, 2))),
                "AddSelection" => ReplyBoolean(message, SetSelection(node.Snapshot, 0, ReadInt32(message, 1), ReadInt32(message, 2))),
                "RemoveSelection" => ReplyBoolean(message, RemoveSelection(node.Snapshot, ReadInt32(message))),
                _ => nint.Zero
            };
        }

        if (iface == EditableTextInterface)
        {
            return method switch
            {
                "SetTextContents" => ReplyBoolean(message, SetTextContents(node.Snapshot, ReadString(message))),
                "InsertText" => ReplyBoolean(message, InsertText(node.Snapshot, ReadInt32(message), ReadString(message, 1), ReadInt32(message, 2))),
                "DeleteText" => ReplyBoolean(message, DeleteText(node.Snapshot, ReadInt32(message), ReadInt32(message, 1))),
                _ => nint.Zero
            };
        }

        if (iface == ValueInterface)
        {
            return method switch
            {
                "GetCurrentValue" => ReplyDouble(message, ParseNumber(node.Snapshot.Value)),
                "GetMinimumValue" => ReplyDouble(message, 0),
                "GetMaximumValue" => ReplyDouble(message, 1),
                "GetMinimumIncrement" => ReplyDouble(message, 0),
                "SetCurrentValue" => ReplyBoolean(message, SetValue(node, ReadDouble(message))),
                _ => nint.Zero
            };
        }

        return nint.Zero;
    }

    private bool SetValue(LinuxAccessibleNode node, double value)
    {
        if ((node.Snapshot.Actions & PlatformAccessibilityAction.SetValue) == 0 ||
            !double.IsFinite(value) || _actionHandler is null || _tree is null)
        {
            return false;
        }
        return _actionHandler(new AccessibilityActionRequest(
            _tree.Version,
            node.Snapshot.StableId,
            PlatformAccessibilityAction.SetValue,
            value.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
    }

    private bool SetCaretOffset(AccessibilityNodeSnapshot node, int offset)
    {
        string value = GetTextValue(node);
        if (_textEditHandler is null || _tree is null || offset < 0 || offset > GetCharacterCount(value))
        {
            return false;
        }
        return _textEditHandler(new AccessibilityTextEditEvent(
            _tree.Version,
            node.StableId,
            GetTextValue(node),
            GetUtf16Offset(value, offset),
            0,
            string.Empty,
            0,
            0,
            AccessibilityTextEditKind.Selection));
    }

    private bool SetTextContents(AccessibilityNodeSnapshot node, string value)
    {
        if (_textEditHandler is null || _tree is null || node.Role != PlatformAccessibilityRole.TextBox)
        {
            return false;
        }

        return _textEditHandler(new AccessibilityTextEditEvent(
            _tree.Version,
            node.StableId,
            value,
            value.Length,
            0,
            string.Empty,
            0,
            0,
            AccessibilityTextEditKind.Commit));
    }

    private bool InsertText(AccessibilityNodeSnapshot node, int position, string value, int length)
    {
        string current = GetTextValue(node);
        if (position < 0 || position > GetCharacterCount(current) || length < 0 || length > GetCharacterCount(value))
        {
            return false;
        }
        int insertionOffset = GetUtf16Offset(current, position);
        int valueLength = GetUtf16Offset(value, length);
        return SetTextContents(node, string.Concat(
            current.AsSpan(0, insertionOffset),
            value.AsSpan(0, valueLength),
            current.AsSpan(insertionOffset)));
    }

    private bool DeleteText(AccessibilityNodeSnapshot node, int start, int end)
    {
        string current = GetTextValue(node);
        int characterCount = GetCharacterCount(current);
        if (start < 0 || end < start || end > characterCount)
        {
            return false;
        }
        int safeStart = GetUtf16Offset(current, start);
        int safeEnd = GetUtf16Offset(current, end);
        return SetTextContents(node, string.Concat(current.AsSpan(0, safeStart), current.AsSpan(safeEnd)));
    }

    private bool SetSelection(AccessibilityNodeSnapshot node, int selection, int start, int end)
    {
        string value = GetTextValue(node);
        if (selection != 0 || start < 0 || end < start || end > GetCharacterCount(value) ||
            _textEditHandler is null || _tree is null)
        {
            return false;
        }
        int utf16Start = GetUtf16Offset(value, start);
        int utf16End = GetUtf16Offset(value, end);
        return _textEditHandler(new AccessibilityTextEditEvent(
            _tree.Version,
            node.StableId,
            value,
            utf16Start,
            utf16End - utf16Start,
            string.Empty,
            0,
            0,
            AccessibilityTextEditKind.Selection));
    }

    private bool RemoveSelection(AccessibilityNodeSnapshot node, int selection)
    {
        if (selection != 0)
        {
            return false;
        }
        int caret = GetCaretOffset(node.StableId);
        return SetSelection(node, 0, caret, caret);
    }

    private int GetSelectionCount(Guid id)
        => _textInput is AccessibilityTextInputSnapshot snapshot &&
           snapshot.StableId == id &&
           snapshot.SelectionLength > 0
            ? 1
            : 0;

    private int GetCaretOffset(Guid id)
        => _textInput is AccessibilityTextInputSnapshot snapshot && snapshot.StableId == id
            ? GetCharacterOffset(snapshot.Text, snapshot.SelectionStart)
            : 0;

    private bool InvokeAction(LinuxAccessibleNode node, PlatformAccessibilityAction action)
    {
        if ((node.Snapshot.Actions & action) == 0 || _actionHandler is null || _tree is null)
        {
            return false;
        }
        return _actionHandler(new AccessibilityActionRequest(_tree.Version, node.Snapshot.StableId, action));
    }

    private bool InvokeIndexedAction(LinuxAccessibleNode node, int index)
    {
        PlatformAccessibilityAction action = GetIndexedAction(node.Snapshot.Actions, index);
        return action != PlatformAccessibilityAction.None && InvokeAction(node, action);
    }

    private static PlatformAccessibilityAction GetIndexedAction(PlatformAccessibilityAction actions, int index)
    {
        if ((actions & PlatformAccessibilityAction.Invoke) != 0)
        {
            if (index == 0)
            {
                return PlatformAccessibilityAction.Invoke;
            }
            index--;
        }
        return index == 0 ? actions & PlatformAccessibilityAction.Focus : PlatformAccessibilityAction.None;
    }

    private static int GetActionCount(PlatformAccessibilityAction actions)
        => ((actions & PlatformAccessibilityAction.Invoke) != 0 ? 1 : 0) +
           ((actions & PlatformAccessibilityAction.Focus) != 0 ? 1 : 0);

    private static nint ReplyActionArray(nint request, PlatformAccessibilityAction actions)
    {
        nint reply = NewMethodReturn(request);
        if (reply == nint.Zero)
        {
            return reply;
        }
        MessageIter iter = default;
        AtSpiDbusNative.dbus_message_iter_init_append(reply, &iter);
        if (OpenContainer(&iter, TypeArray, "(sss)", out MessageIter array))
        {
            AppendAction(&array, actions, PlatformAccessibilityAction.Invoke, "activate");
            AppendAction(&array, actions, PlatformAccessibilityAction.Focus, "focus");
            AtSpiDbusNative.dbus_message_iter_close_container(reply, &iter, &array);
        }
        return reply;
    }

    private static void AppendAction(MessageIter* array, PlatformAccessibilityAction actions, PlatformAccessibilityAction action, string name)
    {
        if ((actions & action) == 0 || !OpenContainer(array, TypeStruct, "sss", out MessageIter structure))
        {
            return;
        }
        AppendString(&structure, name);
        AppendString(&structure, name);
        AppendString(&structure, string.Empty);
        AtSpiDbusNative.dbus_message_iter_close_container((nint)0, array, &structure);
    }

    private string[] GetInterfaces(AccessibilityNodeSnapshot node)
    {
        bool isApplicationRoot = _tree?.Root?.StableId == node.StableId;
        if (node.Role == PlatformAccessibilityRole.TextBox)
        {
            return node.Actions == PlatformAccessibilityAction.None
                ? (isApplicationRoot
                    ? [AccessibleInterface, ApplicationInterface, ComponentInterface, TextInterface, EditableTextInterface]
                    : [AccessibleInterface, ComponentInterface, TextInterface, EditableTextInterface])
                : (isApplicationRoot
                    ? [AccessibleInterface, ApplicationInterface, ComponentInterface, ActionInterface, TextInterface, EditableTextInterface]
                    : [AccessibleInterface, ComponentInterface, ActionInterface, TextInterface, EditableTextInterface]);
        }
        if (node.Role == PlatformAccessibilityRole.Slider)
        {
            return node.Actions == PlatformAccessibilityAction.None
                ? (isApplicationRoot
                    ? [AccessibleInterface, ApplicationInterface, ComponentInterface, ValueInterface]
                    : [AccessibleInterface, ComponentInterface, ValueInterface])
                : (isApplicationRoot
                    ? [AccessibleInterface, ApplicationInterface, ComponentInterface, ActionInterface, ValueInterface]
                    : [AccessibleInterface, ComponentInterface, ActionInterface, ValueInterface]);
        }
        return node.Actions == PlatformAccessibilityAction.None
            ? (isApplicationRoot
                ? [AccessibleInterface, ApplicationInterface, ComponentInterface]
                : [AccessibleInterface, ComponentInterface])
            : (isApplicationRoot
                ? [AccessibleInterface, ApplicationInterface, ComponentInterface, ActionInterface]
                : [AccessibleInterface, ComponentInterface, ActionInterface]);
    }

    private static string GetRoleName(PlatformAccessibilityRole role)
        => role switch
        {
            PlatformAccessibilityRole.Panel => "panel",
            PlatformAccessibilityRole.Text => "text",
            PlatformAccessibilityRole.Button => "push button",
            PlatformAccessibilityRole.Slider => "slider",
            PlatformAccessibilityRole.Heading => "heading",
            PlatformAccessibilityRole.Link => "link",
            PlatformAccessibilityRole.LiveRegion => "grouping",
            PlatformAccessibilityRole.TextBox => "entry",
            _ => "unknown"
        };

    private static string GetTextValue(AccessibilityNodeSnapshot node)
        => string.IsNullOrEmpty(node.Value) ? node.Label : node.Value;

    private static string GetLocale()
        => string.IsNullOrEmpty(System.Globalization.CultureInfo.CurrentCulture.Name)
            ? "C"
            : System.Globalization.CultureInfo.CurrentCulture.Name;

    private static string GetText(AccessibilityNodeSnapshot node, int start, int end)
    {
        string value = GetTextValue(node);
        int count = GetCharacterCount(value);
        int safeStart = GetUtf16Offset(value, Math.Clamp(start, 0, count));
        int safeEnd = end < 0
            ? value.Length
            : GetUtf16Offset(value, Math.Clamp(end, Math.Clamp(start, 0, count), count));
        return value[safeStart..safeEnd];
    }

    private static int GetCharacterCount(string value)
    {
        int count = 0;
        for (int index = 0; index < value.Length; count++)
        {
            index += GetUtf16LengthAt(value, index);
        }
        return count;
    }

    private static int GetUtf16Offset(string value, int characterOffset)
    {
        int index = 0;
        while (characterOffset > 0 && index < value.Length)
        {
            index += GetUtf16LengthAt(value, index);
            characterOffset--;
        }
        return index;
    }

    private static int GetCharacterOffset(string value, int utf16Offset)
    {
        int target = Math.Clamp(utf16Offset, 0, value.Length);
        int index = 0;
        int count = 0;
        while (index < target)
        {
            int length = GetUtf16LengthAt(value, index);
            if (index + length > target)
            {
                break;
            }
            index += length;
            count++;
        }
        return count;
    }

    private static int GetUtf16LengthAt(string value, int index)
        => char.IsHighSurrogate(value[index]) &&
           index + 1 < value.Length &&
           char.IsLowSurrogate(value[index + 1])
            ? 2
            : 1;

    private static double ParseNumber(string value)
        => double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double result)
            ? result
            : 0;

    private static bool Contains(AccessibilityRect bounds, int x, int y)
        => x >= bounds.X && y >= bounds.Y && x < bounds.X + bounds.Width && y < bounds.Y + bounds.Height;

    private static string IntrospectionXml =>
        "<node>" +
        "<interface name='org.freedesktop.DBus.Introspectable'><method name='Introspect'><arg type='s' direction='out'/></method></interface>" +
        "<interface name='org.freedesktop.DBus.Properties'>" +
        "<method name='Get'><arg type='s' direction='in'/><arg type='s' direction='in'/><arg type='v' direction='out'/></method>" +
        "<method name='Set'><arg type='s' direction='in'/><arg type='s' direction='in'/><arg type='v' direction='in'/></method>" +
        "</interface>" +
        "<interface name='org.a11y.atspi.Accessible'><property name='version' type='u' access='read'/>" +
        "<method name='GetName'><arg type='s' direction='out'/></method><method name='GetDescription'><arg type='s' direction='out'/></method>" +
        "<method name='GetRole'><arg type='u' direction='out'/></method><method name='GetRoleName'><arg type='s' direction='out'/></method>" +
        "<method name='GetChildCount'><arg type='i' direction='out'/></method><method name='GetChildAtIndex'><arg type='i' direction='in'/><arg type='(so)' direction='out'/></method>" +
        "<method name='GetChildren'><arg type='a(so)' direction='out'/></method><method name='GetIndexInParent'><arg type='i' direction='out'/></method>" +
        "<method name='GetParent'><arg type='(so)' direction='out'/></method><method name='GetState'><arg type='au' direction='out'/></method>" +
        "<method name='GetAttributes'><arg type='a{ss}' direction='out'/></method><method name='GetApplication'><arg type='(so)' direction='out'/></method>" +
        "<method name='GetInterfaces'><arg type='as' direction='out'/></method><method name='GetRelationSet'><arg type='a(ua(so))' direction='out'/></method>" +
        "</interface>" +
        "<interface name='org.a11y.atspi.Application'><property name='version' type='u' access='read'/>" +
        "<method name='GetLocale'><arg type='i' direction='in'/><arg type='s' direction='out'/></method>" +
        "<method name='GetApplicationBusAddress'><arg type='s' direction='out'/></method><property name='ToolkitName' type='s' access='read'/>" +
        "<property name='Version' type='s' access='read'/><property name='AtspiVersion' type='s' access='read'/><property name='Id' type='i' access='readwrite'/></interface>" +
        "<interface name='org.a11y.atspi.Component'><property name='version' type='u' access='read'/>" +
        "<method name='GetExtents'><arg type='u' direction='in'/><arg type='(iiii)' direction='out'/></method>" +
        "<method name='GetPosition'><arg type='u' direction='in'/><arg type='i' direction='out'/><arg type='i' direction='out'/></method>" +
        "<method name='GetSize'><arg type='i' direction='out'/><arg type='i' direction='out'/></method><method name='GetLayer'><arg type='u' direction='out'/></method>" +
        "<method name='GetMDIZOrder'><arg type='n' direction='out'/></method><method name='GetAlpha'><arg type='d' direction='out'/></method>" +
        "<method name='GrabFocus'><arg type='b' direction='out'/></method><method name='Contains'><arg type='i' direction='in'/><arg type='i' direction='in'/>" +
        "<arg type='u' direction='in'/><arg type='b' direction='out'/></method><method name='GetAccessibleAtPoint'><arg type='i' direction='in'/>" +
        "<arg type='i' direction='in'/><arg type='u' direction='in'/><arg type='(so)' direction='out'/></method></interface>" +
        "<interface name='org.a11y.atspi.Action'><property name='version' type='u' access='read'/>" +
        "<property name='NActions' type='i' access='read'/>" +
        "<method name='GetName'><arg type='i' direction='in'/><arg type='s' direction='out'/></method>" +
        "<method name='GetLocalizedName'><arg type='i' direction='in'/><arg type='s' direction='out'/></method>" +
        "<method name='GetDescription'><arg type='i' direction='in'/><arg type='s' direction='out'/></method>" +
        "<method name='GetKeyBinding'><arg type='i' direction='in'/><arg type='s' direction='out'/></method>" +
        "<method name='GetNActions'><arg type='i' direction='out'/></method><method name='GetActions'><arg type='a(sss)' direction='out'/></method>" +
        "<method name='DoAction'><arg type='i' direction='in'/><arg type='b' direction='out'/></method></interface>" +
        "<interface name='org.a11y.atspi.Text'><property name='version' type='u' access='read'/>" +
        "<method name='GetText'><arg type='i' direction='in'/><arg type='i' direction='in'/><arg type='s' direction='out'/></method>" +
        "<method name='GetCharacterCount'><arg type='i' direction='out'/></method><method name='GetCaretOffset'><arg type='i' direction='out'/></method>" +
        "<method name='GetTextAtOffset'><arg type='i' direction='in'/><arg type='i' direction='in'/><arg type='s' direction='out'/>" +
        "<arg type='i' direction='out'/><arg type='i' direction='out'/></method><method name='GetStringAtOffset'><arg type='i' direction='in'/>" +
        "<arg type='i' direction='in'/><arg type='s' direction='out'/><arg type='i' direction='out'/><arg type='i' direction='out'/></method>" +
        "<method name='GetCharacterAtOffset'><arg type='i' direction='in'/><arg type='i' direction='out'/></method>" +
        "<method name='GetNSelections'><arg type='i' direction='out'/></method><method name='GetSelection'><arg type='i' direction='in'/>" +
        "<arg type='i' direction='out'/><arg type='i' direction='out'/></method><method name='SetCaretOffset'><arg type='i' direction='in'/>" +
        "<arg type='b' direction='out'/></method><method name='SetSelection'><arg type='i' direction='in'/><arg type='i' direction='in'/>" +
        "<arg type='i' direction='in'/><arg type='b' direction='out'/></method><property name='CharacterCount' type='i' access='read'/>" +
        "<property name='CaretOffset' type='i' access='read'/></interface>" +
        "<interface name='org.a11y.atspi.EditableText'><property name='version' type='u' access='read'/>" +
        "<method name='SetTextContents'><arg type='s' direction='in'/><arg type='b' direction='out'/></method>" +
        "<method name='InsertText'><arg type='i' direction='in'/><arg type='s' direction='in'/><arg type='i' direction='in'/><arg type='b' direction='out'/></method>" +
        "<method name='DeleteText'><arg type='i' direction='in'/><arg type='i' direction='in'/><arg type='b' direction='out'/></method></interface>" +
        "<interface name='org.a11y.atspi.Value'><property name='version' type='u' access='read'/>" +
        "<property name='MinimumValue' type='d' access='read'/><property name='MaximumValue' type='d' access='read'/>" +
        "<property name='MinimumIncrement' type='d' access='read'/><property name='CurrentValue' type='d' access='readwrite'/></interface></node>";

    private bool TryResolveNode(string path, out LinuxAccessibleNode? node)
    {
        if (path == RootPath && _tree?.Root is not null)
        {
            return _nodes.TryGetValue(_tree.Root.StableId, out node);
        }
        const string prefix = RootPath + "/";
        if (path.StartsWith(prefix, StringComparison.Ordinal) &&
            Guid.TryParseExact(path.AsSpan(prefix.Length), "N", out Guid id))
        {
            return _nodes.TryGetValue(id, out node);
        }
        node = null;
        return false;
    }

    private static bool TryFind(AccessibilityNodeSnapshot? node, Guid id, out AccessibilityNodeSnapshot? found)
    {
        if (node is null)
        {
            found = null;
            return false;
        }
        if (node.StableId == id)
        {
            found = node;
            return true;
        }
        for (int i = 0; i < node.Children.Count; i++)
        {
            if (TryFind(node.Children[i], id, out found))
            {
                return true;
            }
        }
        found = null;
        return false;
    }

    private static bool TryFindTextBox(AccessibilityNodeSnapshot? node, Guid id, out AccessibilityNodeSnapshot? found)
    {
        bool result = TryFind(node, id, out found);
        return result && found!.Role == PlatformAccessibilityRole.TextBox;
    }

    private static bool SameChildren(AccessibilityNodeSnapshot left, AccessibilityNodeSnapshot right)
    {
        if (left.Children.Count != right.Children.Count)
        {
            return false;
        }
        for (int i = 0; i < left.Children.Count; i++)
        {
            if (left.Children[i].StableId != right.Children[i].StableId)
            {
                return false;
            }
        }
        return true;
    }

    private string GetPath(Guid id)
        => _tree?.Root?.StableId == id ? RootPath : $"{RootPath}/{id:N}";

    private LinuxAccessibleNode? GetChild(LinuxAccessibleNode node, int index)
        => index >= 0 && index < node.Snapshot.Children.Count &&
            _nodes.TryGetValue(node.Snapshot.Children[index].StableId, out LinuxAccessibleNode? child)
            ? child
            : null;

    private LinuxAccessibleNode? GetParent(LinuxAccessibleNode node)
        => node.Parent == Guid.Empty || !_nodes.TryGetValue(node.Parent, out LinuxAccessibleNode? parent) ? null : parent;

    private ObjectReference GetParentReference(LinuxAccessibleNode node)
    {
        if (node.Parent != Guid.Empty && _nodes.TryGetValue(node.Parent, out LinuxAccessibleNode? parent))
        {
            return new ObjectReference(_uniqueName, GetPath(parent.Snapshot.StableId));
        }
        return _tree?.Root?.StableId == node.Snapshot.StableId
            ? _desktopParent
            : new ObjectReference(string.Empty, NullPath);
    }

    private int GetIndexInParent(LinuxAccessibleNode node)
    {
        LinuxAccessibleNode? parent = GetParent(node);
        if (parent is null)
        {
            return -1;
        }
        for (int i = 0; i < parent.Snapshot.Children.Count; i++)
        {
            if (parent.Snapshot.Children[i].StableId == node.Snapshot.StableId)
            {
                return i;
            }
        }
        return -1;
    }

    private LinuxAccessibleNode? FindAccessibleAtPoint(LinuxAccessibleNode root, int x, int y)
    {
        if (!Contains(root.Snapshot.Bounds, x, y))
        {
            return null;
        }
        for (int i = 0; i < root.Snapshot.Children.Count; i++)
        {
            if (_nodes.TryGetValue(root.Snapshot.Children[i].StableId, out LinuxAccessibleNode? child) &&
                FindAccessibleAtPoint(child, x, y) is LinuxAccessibleNode descendant)
            {
                return descendant;
            }
        }
        return root;
    }

    private static nint ReplyTextAtOffset(nint message, AccessibilityNodeSnapshot node)
    {
        string value = GetTextValue(node);
        (int start, int end) = GetTextBoundary(value, ReadInt32(message), ReadInt32(message, 1));
        nint reply = NewMethodReturn(message);
        if (reply == nint.Zero)
        {
            return reply;
        }
        MessageIter iter = default;
        AtSpiDbusNative.dbus_message_iter_init_append(reply, &iter);
        AppendString(&iter, value[GetUtf16Offset(value, start)..GetUtf16Offset(value, end)]);
        AppendInt32(&iter, start);
        AppendInt32(&iter, end);
        return reply;
    }

    private static (int Start, int End) GetTextBoundary(string value, int offset, int boundary)
    {
        int characterCount = GetCharacterCount(value);
        int safeOffset = GetUtf16Offset(value, Math.Clamp(offset, 0, characterCount));
        if (boundary == 0)
        {
            if (safeOffset == value.Length)
            {
                return (characterCount, characterCount);
            }
            int start = GetCharacterOffset(value, safeOffset);
            return (start, start + 1);
        }

        if (boundary == 1)
        {
            int start = safeOffset;
            int end = safeOffset;
            while (start > 0 && !char.IsWhiteSpace(value[start - 1]))
            {
                start--;
            }
            while (end < value.Length && !char.IsWhiteSpace(value[end]))
            {
                end++;
            }
            return (GetCharacterOffset(value, start), GetCharacterOffset(value, end));
        }

        return (0, characterCount);
    }

    private static int GetCharacterAtOffset(AccessibilityNodeSnapshot node, int offset)
    {
        string value = GetTextValue(node);
        int characterCount = GetCharacterCount(value);
        if (offset < 0 || offset >= characterCount)
        {
            return 0;
        }
        int utf16Offset = GetUtf16Offset(value, offset);
        return char.ConvertToUtf32(value, utf16Offset);
    }

    private nint ReplySelection(nint message, Guid id, int selection)
    {
        int start = 0;
        int end = 0;
        if (selection == 0 &&
            _textInput is AccessibilityTextInputSnapshot snapshot &&
            snapshot.StableId == id &&
            snapshot.SelectionLength > 0)
        {
            start = GetCharacterOffset(snapshot.Text, snapshot.SelectionStart);
            end = GetCharacterOffset(snapshot.Text, snapshot.SelectionStart + snapshot.SelectionLength);
        }
        nint reply = NewMethodReturn(message);
        if (reply == nint.Zero)
        {
            return reply;
        }
        MessageIter iter = default;
        AtSpiDbusNative.dbus_message_iter_init_append(reply, &iter);
        AppendInt32(&iter, start);
        AppendInt32(&iter, end);
        return reply;
    }

    private static nint ReplyState(nint message, AccessibilityNodeSnapshot node)
    {
        (uint flags, uint highFlags) = LinuxAtSpiProtocol.GetStateWords(
            node.States,
            node.Actions,
            node.Role);
        nint reply = NewMethodReturn(message);
        if (reply == nint.Zero)
        {
            return reply;
        }
        MessageIter iter = default;
        AtSpiDbusNative.dbus_message_iter_init_append(reply, &iter);
        if (OpenContainer(&iter, TypeArray, "u", out MessageIter array))
        {
            AppendUInt32(&array, flags);
            AppendUInt32(&array, highFlags);
            AtSpiDbusNative.dbus_message_iter_close_container(reply, &iter, &array);
        }
        return reply;
    }

    private static nint ReplyStringArray(nint message, string[] strings)
    {
        nint reply = NewMethodReturn(message);
        if (reply == nint.Zero)
        {
            return reply;
        }
        MessageIter iter = default;
        AtSpiDbusNative.dbus_message_iter_init_append(reply, &iter);
        if (OpenContainer(&iter, TypeArray, "s", out MessageIter array))
        {
            foreach (string value in strings)
            {
                AppendString(&array, value);
            }
            AtSpiDbusNative.dbus_message_iter_close_container(reply, &iter, &array);
        }
        return reply;
    }

    private static nint ReplyEmptyArray(nint message, string signature)
    {
        nint reply = NewMethodReturn(message);
        if (reply == nint.Zero)
        {
            return reply;
        }
        MessageIter iter = default;
        AtSpiDbusNative.dbus_message_iter_init_append(reply, &iter);
        if (OpenContainer(&iter, TypeArray, signature, out MessageIter array))
        {
            AtSpiDbusNative.dbus_message_iter_close_container(reply, &iter, &array);
        }
        return reply;
    }

    private nint ReplyObjectReference(nint message, LinuxAccessibleNode? node)
        => ReplyObjectReference(message, node is null ? string.Empty : GetPath(node.Snapshot.StableId));

    private static nint ReplyObjectReference(nint message, ObjectReference reference)
    {
        nint reply = NewMethodReturn(message);
        if (reply == nint.Zero)
        {
            return reply;
        }
        MessageIter iter = default;
        AtSpiDbusNative.dbus_message_iter_init_append(reply, &iter);
        AppendObjectReference(&iter, reference.BusName, reference.Path);
        return reply;
    }

    private nint ReplyObjectReference(nint message, string path)
    {
        nint reply = NewMethodReturn(message);
        if (reply == nint.Zero)
        {
            return reply;
        }
        MessageIter iter = default;
        AtSpiDbusNative.dbus_message_iter_init_append(reply, &iter);
        AppendObjectReference(&iter, path);
        return reply;
    }

    private static nint ReplyVariantObjectReference(nint message, ObjectReference reference)
    {
        nint reply = NewMethodReturn(message);
        if (reply == nint.Zero)
        {
            return reply;
        }
        MessageIter iter = default;
        AtSpiDbusNative.dbus_message_iter_init_append(reply, &iter);
        if (OpenContainer(&iter, TypeVariant, "(so)", out MessageIter variant))
        {
            AppendObjectReference(&variant, reference.BusName, reference.Path);
            AtSpiDbusNative.dbus_message_iter_close_container(reply, &iter, &variant);
        }
        return reply;
    }

    private nint ReplyChildren(nint message, LinuxAccessibleNode node)
    {
        nint reply = NewMethodReturn(message);
        if (reply == nint.Zero)
        {
            return reply;
        }
        MessageIter iter = default;
        AtSpiDbusNative.dbus_message_iter_init_append(reply, &iter);
        if (OpenContainer(&iter, TypeArray, "(so)", out MessageIter children))
        {
            for (int i = 0; i < node.Snapshot.Children.Count; i++)
            {
                AppendObjectReference(&children, GetPath(node.Snapshot.Children[i].StableId));
            }
            AtSpiDbusNative.dbus_message_iter_close_container(reply, &iter, &children);
        }
        return reply;
    }

    private static nint ReplyRectangle(nint message, AccessibilityRect bounds)
    {
        nint reply = NewMethodReturn(message);
        if (reply == nint.Zero)
        {
            return reply;
        }
        MessageIter iter = default;
        AtSpiDbusNative.dbus_message_iter_init_append(reply, &iter);
        if (OpenContainer(&iter, TypeStruct, "iiii", out MessageIter structure))
        {
            AppendInt32(&structure, (int)bounds.X);
            AppendInt32(&structure, (int)bounds.Y);
            AppendInt32(&structure, Math.Max(0, (int)bounds.Width));
            AppendInt32(&structure, Math.Max(0, (int)bounds.Height));
            AtSpiDbusNative.dbus_message_iter_close_container(reply, &iter, &structure);
        }
        return reply;
    }

    private static nint ReplyPosition(nint message, AccessibilityRect bounds)
    {
        nint reply = NewMethodReturn(message);
        if (reply == nint.Zero)
        {
            return reply;
        }
        MessageIter iter = default;
        AtSpiDbusNative.dbus_message_iter_init_append(reply, &iter);
        AppendInt32(&iter, (int)bounds.X);
        AppendInt32(&iter, (int)bounds.Y);
        return reply;
    }

    private static nint ReplySize(nint message, AccessibilityRect bounds)
    {
        nint reply = NewMethodReturn(message);
        if (reply == nint.Zero)
        {
            return reply;
        }
        MessageIter iter = default;
        AtSpiDbusNative.dbus_message_iter_init_append(reply, &iter);
        AppendInt32(&iter, Math.Max(0, (int)bounds.Width));
        AppendInt32(&iter, Math.Max(0, (int)bounds.Height));
        return reply;
    }

    private static nint ReplyString(nint message, string value)
    {
        nint reply = NewMethodReturn(message);
        if (reply != nint.Zero)
        {
            MessageIter iter = default;
            AtSpiDbusNative.dbus_message_iter_init_append(reply, &iter);
            AppendString(&iter, value);
        }
        return reply;
    }

    private static nint ReplyInt32(nint message, int value)
    {
        nint reply = NewMethodReturn(message);
        if (reply != nint.Zero)
        {
            MessageIter iter = default;
            AtSpiDbusNative.dbus_message_iter_init_append(reply, &iter);
            AppendInt32(&iter, value);
        }
        return reply;
    }

    private static nint ReplyInt16(nint message, short value)
    {
        nint reply = NewMethodReturn(message);
        if (reply != nint.Zero)
        {
            MessageIter iter = default;
            AtSpiDbusNative.dbus_message_iter_init_append(reply, &iter);
            AppendBasic(&iter, (byte)'n', &value);
        }
        return reply;
    }

    private static nint ReplyUInt32(nint message, uint value)
    {
        nint reply = NewMethodReturn(message);
        if (reply != nint.Zero)
        {
            MessageIter iter = default;
            AtSpiDbusNative.dbus_message_iter_init_append(reply, &iter);
            AppendUInt32(&iter, value);
        }
        return reply;
    }

    private static nint ReplyDouble(nint message, double value)
    {
        nint reply = NewMethodReturn(message);
        if (reply != nint.Zero)
        {
            MessageIter iter = default;
            AtSpiDbusNative.dbus_message_iter_init_append(reply, &iter);
            AppendBasic(&iter, TypeDouble, &value);
        }
        return reply;
    }

    private static nint ReplyBoolean(nint message, bool value)
    {
        nint reply = NewMethodReturn(message);
        if (reply != nint.Zero)
        {
            int nativeBoolean = value ? 1 : 0;
            MessageIter iter = default;
            AtSpiDbusNative.dbus_message_iter_init_append(reply, &iter);
            AppendBasic(&iter, TypeBoolean, &nativeBoolean);
        }
        return reply;
    }

    private static nint NewMethodReturn(nint message)
        => AtSpiDbusNative.dbus_message_new_method_return(message);

    private static nint NewError(nint message, string name, string text)
    {
        byte[] nameBytes = Utf8(name);
        byte[] textBytes = Utf8(text);
        fixed (byte* namePointer = nameBytes)
        fixed (byte* textPointer = textBytes)
        {
            return AtSpiDbusNative.dbus_message_new_error(message, namePointer, textPointer);
        }
    }

    private static nint NewMethodCall(string destination, string path, string iface, string method)
    {
        byte[] destinationBytes = Utf8(destination);
        byte[] pathBytes = Utf8(path);
        byte[] ifaceBytes = Utf8(iface);
        byte[] methodBytes = Utf8(method);
        fixed (byte* destinationPointer = destinationBytes)
        fixed (byte* pathPointer = pathBytes)
        fixed (byte* ifacePointer = ifaceBytes)
        fixed (byte* methodPointer = methodBytes)
        {
            return AtSpiDbusNative.dbus_message_new_method_call(destinationPointer, pathPointer, ifacePointer, methodPointer);
        }
    }

    private static nint NewSignal(string path, string iface, string member)
    {
        byte[] pathBytes = Utf8(path);
        byte[] ifaceBytes = Utf8(iface);
        byte[] memberBytes = Utf8(member);
        fixed (byte* pathPointer = pathBytes)
        fixed (byte* ifacePointer = ifaceBytes)
        fixed (byte* memberPointer = memberBytes)
        {
            return AtSpiDbusNative.dbus_message_new_signal(pathPointer, ifacePointer, memberPointer);
        }
    }

    private bool Send(nint message)
    {
        if (_connection == nint.Zero || message == nint.Zero)
        {
            return false;
        }
        uint serial = 0;
        bool sent = AtSpiDbusNative.dbus_connection_send(_connection, message, &serial) != 0;
        if (sent)
        {
            AtSpiDbusNative.dbus_connection_flush(_connection);
        }
        return sent;
    }

    private void AppendObjectReference(MessageIter* iter, string path)
        => AppendObjectReference(
            iter,
            path.Length == 0 ? string.Empty : _uniqueName,
            path.Length == 0 ? NullPath : path);

    private static void AppendObjectReference(MessageIter* iter, string busName, string path)
    {
        if (!OpenContainer(iter, TypeStruct, "so", out MessageIter structure))
        {
            return;
        }
        AppendString(&structure, busName);
        AppendString(&structure, path, objectName: true);
        AtSpiDbusNative.dbus_message_iter_close_container((nint)0, iter, &structure);
    }

    private static bool TryReadObjectReference(nint message, out ObjectReference reference)
    {
        reference = default;
        MessageIter iter = default;
        if (AtSpiDbusNative.dbus_message_iter_init(message, &iter) == 0 ||
            AtSpiDbusNative.dbus_message_iter_get_arg_type(&iter) != TypeStruct)
        {
            return false;
        }

        MessageIter structure = default;
        AtSpiDbusNative.dbus_message_iter_recurse(&iter, &structure);
        if (AtSpiDbusNative.dbus_message_iter_get_arg_type(&structure) != TypeString)
        {
            return false;
        }
        byte* busName = null;
        AtSpiDbusNative.dbus_message_iter_get_basic(&structure, &busName);
        if (AtSpiDbusNative.dbus_message_iter_next(&structure) == 0 ||
            AtSpiDbusNative.dbus_message_iter_get_arg_type(&structure) != TypeObjectPath)
        {
            return false;
        }
        byte* path = null;
        AtSpiDbusNative.dbus_message_iter_get_basic(&structure, &path);
        reference = new ObjectReference(
            Marshal.PtrToStringUTF8((nint)busName) ?? string.Empty,
            Marshal.PtrToStringUTF8((nint)path) ?? string.Empty);
        return true;
    }

    private static void AppendEmptyProperties(MessageIter* iter)
    {
        if (OpenContainer(iter, TypeArray, "{sv}", out MessageIter properties))
        {
            AtSpiDbusNative.dbus_message_iter_close_container((nint)0, iter, &properties);
        }
    }

    private static void AppendRectangle(MessageIter* iter, AccessibilityRect bounds)
    {
        if (OpenContainer(iter, TypeStruct, "iiii", out MessageIter rectangle))
        {
            AppendInt32(&rectangle, (int)bounds.X);
            AppendInt32(&rectangle, (int)bounds.Y);
            AppendInt32(&rectangle, Math.Max(0, (int)bounds.Width));
            AppendInt32(&rectangle, Math.Max(0, (int)bounds.Height));
            AtSpiDbusNative.dbus_message_iter_close_container((nint)0, iter, &rectangle);
        }
    }

    private static void AppendBoolean(MessageIter* iter, bool value)
    {
        int boolean = value ? 1 : 0;
        AppendBasic(iter, TypeBoolean, &boolean);
    }

    private static bool OpenContainer(MessageIter* parent, byte type, string signature, out MessageIter child)
    {
        MessageIter local = default;
        byte[] bytes = Utf8(signature);
        fixed (byte* pointer = bytes)
        {
            byte* innerSignature = type is TypeStruct or TypeDictEntry ? null : pointer;
            bool opened = AtSpiDbusNative.dbus_message_iter_open_container(parent, type, innerSignature, &local) != 0;
            child = local;
            return opened;
        }
    }

    private static void AppendString(MessageIter* iter, string value, bool objectName = false)
    {
        byte[] bytes = Utf8(value);
        fixed (byte* pointer = bytes)
        {
            byte* valuePointer = pointer;
            AppendBasic(iter, objectName ? TypeObjectPath : TypeString, &valuePointer);
        }
    }

    private static void AppendInt32(MessageIter* iter, int value)
    {
        int copy = value;
        AppendBasic(iter, TypeInt32, &copy);
    }

    private static void AppendUInt32(MessageIter* iter, uint value)
    {
        uint copy = value;
        AppendBasic(iter, TypeUInt32, &copy);
    }
    private static void AppendBasic(MessageIter* iter, byte type, void* value)
    {
        if (AtSpiDbusNative.dbus_message_iter_append_basic(iter, type, value) == 0)
        {
            throw new InvalidOperationException("Failed to append an AT-SPI D-Bus value.");
        }
    }

    private static int ReadInt32(nint message, int index = 0)
    {
        if (TryGetArgument(message, index, TypeInt32, out MessageIter iter))
        {
            int value = 0;
            AtSpiDbusNative.dbus_message_iter_get_basic(&iter, &value);
            return value;
        }
        return 0;
    }

    private static double ReadDouble(nint message)
    {
        if (TryGetArgument(message, 0, TypeDouble, out MessageIter iter))
        {
            double value = 0;
            AtSpiDbusNative.dbus_message_iter_get_basic(&iter, &value);
            return value;
        }
        return double.NaN;
    }

    private static bool TryGetArgument(nint message, int index, int type, out MessageIter iter)
    {
        MessageIter local = default;
        if (AtSpiDbusNative.dbus_message_iter_init(message, &local) == 0)
        {
            iter = default;
            return false;
        }
        for (int i = 0; i < index; i++)
        {
            if (AtSpiDbusNative.dbus_message_iter_next(&local) == 0)
            {
                iter = default;
                return false;
            }
        }
        if (AtSpiDbusNative.dbus_message_iter_get_arg_type(&local) != type)
        {
            iter = default;
            return false;
        }
        iter = local;
        return true;
    }

    private static string ReadNativeString(byte* value)
        => Marshal.PtrToStringUTF8((nint)value) ?? string.Empty;

    private static string ReadString(nint message, int index = 0)
    {
        if (!TryGetArgument(message, index, TypeString, out MessageIter iter))
        {
            return string.Empty;
        }
        byte* value = null;
        AtSpiDbusNative.dbus_message_iter_get_basic(&iter, &value);
        return Marshal.PtrToStringUTF8((nint)value) ?? string.Empty;
    }

    private static int ReadNestedInt32(nint message, int index)
    {
        if (!TryGetArgument(message, index, TypeVariant, out MessageIter variant))
        {
            return 0;
        }
        MessageIter nested = default;
        AtSpiDbusNative.dbus_message_iter_recurse(&variant, &nested);
        int value = 0;
        if (AtSpiDbusNative.dbus_message_iter_get_arg_type(&nested) == TypeInt32)
        {
            AtSpiDbusNative.dbus_message_iter_get_basic(&nested, &value);
        }
        return value;
    }

    private static nint ReplyVariantInt32(nint message, int value)
    {
        nint reply = NewMethodReturn(message);
        if (reply == nint.Zero)
        {
            return reply;
        }
        MessageIter iter = default;
        AtSpiDbusNative.dbus_message_iter_init_append(reply, &iter);
        if (OpenContainer(&iter, TypeVariant, "i", out MessageIter variant))
        {
            AppendInt32(&variant, value);
            AtSpiDbusNative.dbus_message_iter_close_container(reply, &iter, &variant);
        }
        return reply;
    }

    private static nint ReplyVariantUInt32(nint message, uint value)
    {
        nint reply = NewMethodReturn(message);
        if (reply == nint.Zero)
        {
            return reply;
        }
        MessageIter iter = default;
        AtSpiDbusNative.dbus_message_iter_init_append(reply, &iter);
        if (OpenContainer(&iter, TypeVariant, "u", out MessageIter variant))
        {
            AppendUInt32(&variant, value);
            AtSpiDbusNative.dbus_message_iter_close_container(reply, &iter, &variant);
        }
        return reply;
    }

    private static nint ReplyVariantString(nint message, string value)
    {
        nint reply = NewMethodReturn(message);
        if (reply == nint.Zero)
        {
            return reply;
        }
        MessageIter iter = default;
        AtSpiDbusNative.dbus_message_iter_init_append(reply, &iter);
        if (OpenContainer(&iter, TypeVariant, "s", out MessageIter variant))
        {
            AppendString(&variant, value);
            AtSpiDbusNative.dbus_message_iter_close_container(reply, &iter, &variant);
        }
        return reply;
    }

    private static byte[] Utf8(string value)
        => System.Text.Encoding.UTF8.GetBytes(value + '\0');

    private void Disconnect()
    {
        if (_connection != nint.Zero)
        {
            if (_filterRegistered)
            {
                AtSpiDbusNative.dbus_connection_remove_filter(
                    _connection,
                    (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, int>)&FilterMessage,
                    GCHandle.ToIntPtr(_selfHandle));
                _filterRegistered = false;
            }
            AtSpiDbusNative.dbus_connection_close(_connection);
            AtSpiDbusNative.dbus_connection_unref(_connection);
            _connection = nint.Zero;
        }
        _uniqueName = string.Empty;
        _desktopParent = default;
    }

    private static bool IsNativeFailure(Exception exception)
        => exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or
            SEHException or InvalidOperationException;

    private void PublishTreeEvents(AccessibilityNodeSnapshot oldNode, AccessibilityNodeSnapshot newNode)
    {
        if (oldNode.Label != newNode.Label)
        {
            EmitPropertyChange(newNode.StableId, "accessible-name", newNode.Label);
        }
        if (oldNode.Value != newNode.Value)
        {
            EmitPropertyChange(newNode.StableId, "accessible-value", newNode.Value);
            if (newNode.Role == PlatformAccessibilityRole.TextBox)
            {
                EmitTextChanges(newNode.StableId, oldNode.Value, newNode.Value);
            }
        }
        if (oldNode.Bounds != newNode.Bounds)
        {
            EmitBoundsChanged(newNode.StableId, newNode.Bounds);
        }
        if (oldNode.States != newNode.States)
        {
            EmitStateChanges(newNode.StableId, oldNode.States, newNode.States);
        }
        if (!SameChildren(oldNode, newNode))
        {
            for (int i = 0; i < oldNode.Children.Count; i++)
            {
                AccessibilityNodeSnapshot child = oldNode.Children[i];
                if (!ContainsChild(newNode, child.StableId))
                {
                    EmitChildrenChanged(newNode.StableId, "remove", i, child.StableId);
                }
            }
            for (int i = 0; i < newNode.Children.Count; i++)
            {
                AccessibilityNodeSnapshot child = newNode.Children[i];
                if (!ContainsChild(oldNode, child.StableId))
                {
                    EmitChildrenChanged(newNode.StableId, "add", i, child.StableId);
                }
            }
        }
        for (int i = 0; i < newNode.Children.Count; i++)
        {
            AccessibilityNodeSnapshot child = newNode.Children[i];
            if (TryFind(oldNode, child.StableId, out AccessibilityNodeSnapshot? oldChild))
            {
                PublishTreeEvents(oldChild!, child);
            }
        }
    }

    private void EmitBoundsChanged(Guid id, AccessibilityRect bounds)
    {
                nint signal = NewSignal(GetPath(id), EventInterface, "BoundsChanged");
                if (signal == nint.Zero)
                {
                    return;
                }
                try
                {
                    MessageIter iter = default;
                    AtSpiDbusNative.dbus_message_iter_init_append(signal, &iter);
                    AppendString(&iter, "accessible-bounds");
                    AppendInt32(&iter, 0);
                    AppendInt32(&iter, 0);
                    if (OpenContainer(&iter, TypeVariant, "(iiii)", out MessageIter variant))
                    {
                        AppendRectangle(&variant, bounds);
                        AtSpiDbusNative.dbus_message_iter_close_container(signal, &iter, &variant);
                    }
                    AppendEmptyProperties(&iter);
                    Send(signal);
                }
                finally
                {
                    AtSpiDbusNative.dbus_message_unref(signal);
                }
    }

    private void EmitStateChanges(Guid id, PlatformAccessibilityState oldStates, PlatformAccessibilityState newStates)
    {
                EmitStateChanged(id, "focused", oldStates, newStates, PlatformAccessibilityState.Focused);
                EmitStateChanged(id, "pressed", oldStates, newStates, PlatformAccessibilityState.Pressed);
                EmitStateChanged(id, "selected", oldStates, newStates, PlatformAccessibilityState.Selected);
                EmitStateChanged(id, "checked", oldStates, newStates, PlatformAccessibilityState.Checked);
                EmitStateChanged(id, "expanded", oldStates, newStates, PlatformAccessibilityState.Expanded);
                EmitStateChanged(id, "expanded", oldStates, newStates, PlatformAccessibilityState.Collapsed, inverted: true);
                EmitStateChanged(id, "enabled", oldStates, newStates, PlatformAccessibilityState.Disabled, inverted: true);
                EmitStateChanged(id, "sensitive", oldStates, newStates, PlatformAccessibilityState.Disabled, inverted: true);
                EmitStateChanged(id, "required", oldStates, newStates, PlatformAccessibilityState.Required);
                EmitStateChanged(id, "invalid-entry", oldStates, newStates, PlatformAccessibilityState.Invalid);
                EmitStateChanged(id, "busy", oldStates, newStates, PlatformAccessibilityState.Busy);
                EmitStateChanged(id, "read-only", oldStates, newStates, PlatformAccessibilityState.ReadOnly);
    }

    private void EmitStateChanged(
        Guid id,
        string name,
        PlatformAccessibilityState oldStates,
        PlatformAccessibilityState newStates,
        PlatformAccessibilityState state,
        bool inverted = false)
    {
                bool oldValue = (oldStates & state) != 0;
                bool newValue = (newStates & state) != 0;
                if (oldValue == newValue)
                {
                    return;
                }
                if (inverted)
                {
                    newValue = !newValue;
                }

                nint signal = NewSignal(GetPath(id), EventInterface, "StateChanged");
                if (signal == nint.Zero)
                {
                    return;
                }
                try
                {
                    MessageIter iter = default;
                    AtSpiDbusNative.dbus_message_iter_init_append(signal, &iter);
                    AppendString(&iter, name);
                    AppendInt32(&iter, newValue ? 1 : 0);
                    AppendInt32(&iter, 0);
                    if (OpenContainer(&iter, TypeVariant, "b", out MessageIter variant))
                    {
                        AppendBoolean(&variant, newValue);
                        AtSpiDbusNative.dbus_message_iter_close_container(signal, &iter, &variant);
                    }
                    AppendEmptyProperties(&iter);
                    Send(signal);
                }
                finally
                {
                    AtSpiDbusNative.dbus_message_unref(signal);
                }
    }

    private void EmitChildrenChanged(Guid parentId, string operation, int index, Guid childId)
    {
                nint signal = NewSignal(GetPath(parentId), EventInterface, "ChildrenChanged");
                if (signal == nint.Zero)
                {
                    return;
                }
                try
                {
                    MessageIter iter = default;
                    AtSpiDbusNative.dbus_message_iter_init_append(signal, &iter);
                    AppendString(&iter, operation);
                    AppendInt32(&iter, index);
                    AppendInt32(&iter, 0);
                    if (OpenContainer(&iter, TypeVariant, "(so)", out MessageIter variant))
                    {
                        AppendObjectReference(&variant, GetPath(childId));
                        AtSpiDbusNative.dbus_message_iter_close_container(signal, &iter, &variant);
                    }
                    AppendEmptyProperties(&iter);
                    Send(signal);
                }
                finally
                {
                    AtSpiDbusNative.dbus_message_unref(signal);
                }
    }

    private void EmitTextChanges(Guid id, string previous, string current)
    {
                int prefix = 0;
                int common = Math.Min(previous.Length, current.Length);
                while (prefix < common && previous[prefix] == current[prefix])
                {
                    prefix++;
                }
                if (prefix > 0 && prefix < previous.Length && prefix < current.Length &&
                    char.IsHighSurrogate(previous[prefix - 1]) &&
                    char.IsHighSurrogate(current[prefix - 1]))
                {
                    prefix--;
                }
                int characterOffset = GetCharacterOffset(previous, prefix);
                int removed = previous.Length - prefix;
                if (removed > 0)
                {
                    EmitTextChanged(id, "delete", characterOffset, previous[prefix..]);
                }
                int inserted = current.Length - prefix;
                if (inserted > 0)
                {
                    EmitTextChanged(id, "insert", characterOffset, current[prefix..]);
                }
    }

    private void EmitTextChanged(Guid id, string detail, int start, string text)
    {
                nint signal = NewSignal(GetPath(id), EventInterface, "TextChanged");
                if (signal == nint.Zero)
                {
                    return;
                }
                try
                {
                    MessageIter iter = default;
                    AtSpiDbusNative.dbus_message_iter_init_append(signal, &iter);
                    AppendString(&iter, detail);
                    AppendInt32(&iter, start);
                    AppendInt32(&iter, GetCharacterCount(text));
                    if (OpenContainer(&iter, TypeVariant, "s", out MessageIter variant))
                    {
                        AppendString(&variant, text);
                        AtSpiDbusNative.dbus_message_iter_close_container(signal, &iter, &variant);
                    }
                    AppendEmptyProperties(&iter);
                    Send(signal);
                }
                finally
                {
                    AtSpiDbusNative.dbus_message_unref(signal);
                }
    }

    private static bool ContainsChild(AccessibilityNodeSnapshot node, Guid stableId)
    {
                for (int i = 0; i < node.Children.Count; i++)
                {
                    if (node.Children[i].StableId == stableId)
                    {
                        return true;
                    }
                }
                return false;
    }

    private readonly record struct ObjectReference(string BusName, string Path);
    private sealed record LinuxAccessibleNode(AccessibilityNodeSnapshot Snapshot, Guid Parent);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    [SuppressMessage("Usage", "CA1031", Justification = "Exceptions must not cross the unmanaged D-Bus callback boundary.")]
    private static int FilterMessage(nint connection, nint message, nint userData)
    {
        try
        {
            GCHandle handle = GCHandle.FromIntPtr(userData);
            if (handle.Target is LinuxAtSpiDbusHost host && host.Dispatch(message))
            {
                return HandlerHandled;
            }
            return HandlerNotYetHandled;
        }
        catch
        {
            return HandlerNotYetHandled;
        }
    }
}
