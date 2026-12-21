using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Aibou.Platform;

namespace Aibou.Platform.Windows;

[GeneratedComClass]
internal sealed unsafe partial class WindowsUiaNodeProvider :
    IRawElementProviderSimple,
    IRawElementProviderFragment,
    IInvokeProvider,
    IValueProvider
{
    private readonly WindowsAccessibilityTransport _transport;
    private readonly Guid _stableId;
    private readonly long _attachmentGeneration;
    private readonly bool _isWindowRootNode;

    internal WindowsUiaNodeProvider(
        WindowsAccessibilityTransport transport,
        Guid stableId,
        long attachmentGeneration,
        bool isWindowRootNode = false)
    {
        _transport = transport;
        _stableId = stableId;
        _attachmentGeneration = attachmentGeneration;
        _isWindowRootNode = isWindowRootNode;
    }

    internal bool IsAvailable => TryGetNode(out _, out _);

    [PreserveSig]
    public int get_ProviderOptions(out int options)
    {
        options = WindowsUiaNative.ProviderOptionsServerSide | WindowsUiaNative.ProviderOptionsUseComThreading;
        return 0;
    }

    [PreserveSig]
    public int GetPatternProvider(int patternId, out nint provider)
    {
        provider = nint.Zero;
        if (!TryGetNode(out AccessibilityNodeSnapshot node, out _))
        {
            return WindowsUiaNative.ErrorNotAvailable;
        }

        if (patternId == WindowsUiaNative.InvokePatternId &&
            (node.Actions & PlatformAccessibilityAction.Invoke) != 0)
        {
            provider = (nint)ComInterfaceMarshaller<IInvokeProvider>.ConvertToUnmanaged(this);
        }
        else if (patternId == WindowsUiaNative.ValuePatternId &&
            (node.Role == PlatformAccessibilityRole.TextBox ||
             (node.Actions & PlatformAccessibilityAction.SetValue) != 0))
        {
            provider = (nint)ComInterfaceMarshaller<IValueProvider>.ConvertToUnmanaged(this);
        }

        return 0;
    }

    [PreserveSig]
    public int GetPropertyValue(int propertyId, nint value)
    {
        if (value == nint.Zero)
        {
            return WindowsUiaNative.ErrorPointer;
        }

        if (!TryGetNode(out AccessibilityNodeSnapshot node, out _))
        {
            return WindowsUiaNative.ErrorNotAvailable;
        }

        switch (propertyId)
        {
            case WindowsUiaNative.ControlTypePropertyId:
                WindowsVariant.WriteInt32(value, ControlType(node.Role));
                break;
            case WindowsUiaNative.NamePropertyId:
                WindowsVariant.WriteString(value, string.IsNullOrEmpty(node.Label) ? node.Value : node.Label);
                break;
            case WindowsUiaNative.AutomationIdPropertyId:
                WindowsVariant.WriteString(value, node.Id);
                break;
            case WindowsUiaNative.HasKeyboardFocusPropertyId:
                WindowsVariant.WriteBoolean(value, (node.States & PlatformAccessibilityState.Focused) != 0);
                break;
            case WindowsUiaNative.IsKeyboardFocusablePropertyId:
                WindowsVariant.WriteBoolean(value, (node.Actions & PlatformAccessibilityAction.Focus) != 0);
                break;
            case WindowsUiaNative.IsEnabledPropertyId:
                WindowsVariant.WriteBoolean(value, (node.States & PlatformAccessibilityState.Disabled) == 0);
                break;
            case WindowsUiaNative.IsControlElementPropertyId:
                WindowsVariant.WriteBoolean(value, true);
                break;
            case WindowsUiaNative.IsContentElementPropertyId:
                WindowsVariant.WriteBoolean(value, node.Role is not PlatformAccessibilityRole.Panel);
                break;
            case WindowsUiaNative.LiveSettingPropertyId:
                WindowsVariant.WriteInt32(value, (int)node.Politeness);
                break;
            default:
                WindowsVariant.WriteEmpty(value);
                break;
        }

        return 0;
    }

    [PreserveSig]
    public int get_HostRawElementProvider(out nint provider)
    {
        if (!TryGetNode(out _, out _))
        {
            provider = nint.Zero;
            return WindowsUiaNative.ErrorNotAvailable;
        }

        return WindowsUiaNative.HostProviderFromHwnd(_transport.NativeHandle, out provider);
    }

    [PreserveSig]
    public int Navigate(int direction, out IRawElementProviderFragment? provider)
    {
        provider = null;
        if (!TryGetNode(out AccessibilityNodeSnapshot node, out _))
        {
            return WindowsUiaNative.ErrorNotAvailable;
        }

        switch (direction)
        {
            case 0:
                if (_transport.TryGetParent(node.StableId, _attachmentGeneration, out AccessibilityNodeSnapshot parent, out _))
                {
                    provider = CreateProvider(parent);
                }
                break;
            case 3:
                if (node.Children.Count > 0)
                {
                    provider = CreateProvider(node.Children[0]);
                }
                break;
            case 4:
                if (node.Children.Count > 0)
                {
                    provider = CreateProvider(node.Children[node.Children.Count - 1]);
                }
                break;
            case 1:
            case 2:
                if (_transport.TryGetParent(node.StableId, _attachmentGeneration, out parent, out _))
                {
                    int index = FindChildIndex(parent.Children, node.StableId);
                    int siblingIndex = direction == 1 ? index + 1 : index - 1;
                    if ((uint)siblingIndex < (uint)parent.Children.Count)
                    {
                        provider = CreateProvider(parent.Children[siblingIndex]);
                    }
                }
                break;
            default:
                return WindowsUiaNative.ErrorFailure;
        }

        return 0;
    }

    [PreserveSig]
    public unsafe int GetRuntimeId(out nint runtimeId)
    {
        runtimeId = nint.Zero;
        if (!TryGetNode(out AccessibilityNodeSnapshot node, out _))
        {
            return WindowsUiaNative.ErrorNotAvailable;
        }

        const int runtimeIdLength = 6;
        const int stableIdByteLength = 16;
        runtimeId = WindowsUiaNative.SafeArrayCreateVector(3, 0, runtimeIdLength);
        if (runtimeId == nint.Zero)
        {
            return WindowsUiaNative.ErrorOutOfMemory;
        }

        Span<int> values = stackalloc int[runtimeIdLength];
        Span<byte> identity = stackalloc byte[stableIdByteLength];
        node.StableId.TryWriteBytes(identity);
        values[0] = -1;
        values[1] = unchecked((int)_transport.NativeHandle);
        for (int i = 0; i < stableIdByteLength / sizeof(int); i++)
        {
            values[i + 2] = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(
                identity.Slice(i * sizeof(int), sizeof(int)));
        }

        for (int i = 0; i < values.Length; i++)
        {
            int index = i;
            int item = values[i];
            if (WindowsUiaNative.SafeArrayPutElement(runtimeId, &index, &item) < 0)
            {
                _ = WindowsUiaNative.SafeArrayDestroy(runtimeId);
                runtimeId = nint.Zero;
                return WindowsUiaNative.ErrorFailure;
            }
        }

        return 0;
    }

    [PreserveSig]
    public int get_BoundingRectangle(out UiaRect rectangle)
    {
        if (!TryGetNode(out AccessibilityNodeSnapshot node, out _))
        {
            rectangle = default;
            return WindowsUiaNative.ErrorNotAvailable;
        }

        WindowsUiaNative.NativePoint origin = GetClientOrigin();
        double scale = _transport.DpiScale;
        rectangle = new UiaRect
        {
            Left = origin.X + node.Bounds.X * scale,
            Top = origin.Y + node.Bounds.Y * scale,
            Width = node.Bounds.Width * scale,
            Height = node.Bounds.Height * scale
        };
        return 0;
    }

    [PreserveSig]
    public int GetEmbeddedFragmentRoots(out nint roots)
    {
        if (!TryGetNode(out _, out _))
        {
            roots = nint.Zero;
            return WindowsUiaNative.ErrorNotAvailable;
        }

        roots = nint.Zero;
        return 0;
    }

    [PreserveSig]
    public int SetFocus()
    {
        if (!TryGetNode(out AccessibilityNodeSnapshot node, out _))
        {
            return WindowsUiaNative.ErrorNotAvailable;
        }

        if ((node.Actions & PlatformAccessibilityAction.Focus) == 0 ||
            (node.States & PlatformAccessibilityState.Disabled) != 0)
        {
            return WindowsUiaNative.ErrorAccessDenied;
        }

        _transport.FocusWindow();
        int result = _transport.PerformAction(
            node.StableId,
            _attachmentGeneration,
            PlatformAccessibilityAction.Focus,
            null);
        if (result >= 0)
        {
            _transport.NotifyFocusChanged();
        }

        return result;
    }

    [PreserveSig]
    public int get_FragmentRoot(out IRawElementProviderFragmentRoot? root)
    {
        if (!TryGetNode(out _, out _))
        {
            root = null;
            return WindowsUiaNative.ErrorNotAvailable;
        }

        WindowsUiaRootProvider? currentRoot = _transport.RootProvider;
        if (currentRoot is null || !currentRoot.IsAvailable)
        {
            root = null;
            return WindowsUiaNative.ErrorNotAvailable;
        }

        root = currentRoot;
        return 0;
    }

    [PreserveSig]
    public int Invoke()
    {
        if (!TryGetNode(out AccessibilityNodeSnapshot node, out _))
        {
            return WindowsUiaNative.ErrorNotAvailable;
        }

        if ((node.Actions & PlatformAccessibilityAction.Invoke) == 0 ||
            (node.States & PlatformAccessibilityState.Disabled) != 0)
        {
            return WindowsUiaNative.ErrorAccessDenied;
        }

        return _transport.PerformAction(
            node.StableId,
            _attachmentGeneration,
            PlatformAccessibilityAction.Invoke,
            null);
    }

    [PreserveSig]
    public int SetValue(string value)
    {
        if (!TryGetNode(out AccessibilityNodeSnapshot node, out _))
        {
            return WindowsUiaNative.ErrorNotAvailable;
        }

        if ((node.Actions & PlatformAccessibilityAction.SetValue) == 0 ||
            (node.States & (PlatformAccessibilityState.Disabled | PlatformAccessibilityState.ReadOnly)) != 0)
        {
            return WindowsUiaNative.ErrorAccessDenied;
        }

        return _transport.PerformAction(
            node.StableId,
            _attachmentGeneration,
            PlatformAccessibilityAction.SetValue,
            value);
    }

    [PreserveSig]
    public int get_Value([MarshalAs(UnmanagedType.BStr)] out string value)
    {
        if (!TryGetNode(out AccessibilityNodeSnapshot node, out _))
        {
            value = string.Empty;
            return WindowsUiaNative.ErrorNotAvailable;
        }

        value = node.Value;
        return 0;
    }

    [PreserveSig]
    public int get_IsReadOnly([MarshalAs(UnmanagedType.Bool)] out bool value)
    {
        if (!TryGetNode(out AccessibilityNodeSnapshot node, out _))
        {
            value = true;
            return WindowsUiaNative.ErrorNotAvailable;
        }

        value = (node.Actions & PlatformAccessibilityAction.SetValue) == 0 ||
            (node.States & PlatformAccessibilityState.ReadOnly) != 0;
        return 0;
    }

    internal int ElementProviderFromPoint(double x, double y, out IRawElementProviderFragment? provider)
    {
        provider = null;
        if (!TryGetNode(out AccessibilityNodeSnapshot root, out _))
        {
            return WindowsUiaNative.ErrorNotAvailable;
        }

        provider = FindAtPoint(root, x, y);
        return 0;
    }

    internal int GetFocusedElement(out IRawElementProviderFragment? provider)
    {
        provider = null;
        if (!TryGetNode(out AccessibilityNodeSnapshot root, out _))
        {
            return WindowsUiaNative.ErrorNotAvailable;
        }

        provider = FindFocused(root);
        return 0;
    }

    private bool TryGetNode(out AccessibilityNodeSnapshot node, out ulong version)
    {
        return _isWindowRootNode
            ? _transport.TryGetRoot(_stableId, _attachmentGeneration, out node, out version)
            : _transport.TryGetNode(_stableId, _attachmentGeneration, out node, out version);
    }

    private IRawElementProviderFragment CreateProvider(AccessibilityNodeSnapshot node)
    {
        WindowsUiaRootProvider? root = _transport.RootProvider;
        return root?.RootStableId == node.StableId && root.IsAvailable
            ? root
            : new WindowsUiaNodeProvider(_transport, node.StableId, _attachmentGeneration);
    }

    private IRawElementProviderFragment? FindAtPoint(AccessibilityNodeSnapshot node, double x, double y)
    {
        WindowsUiaNative.NativePoint origin = GetClientOrigin();
        double scale = _transport.DpiScale;
        double localX = (x - origin.X) / scale;
        double localY = (y - origin.Y) / scale;
        for (int i = node.Children.Count - 1; i >= 0; i--)
        {
            AccessibilityNodeSnapshot child = node.Children[i];
            if (Contains(child.Bounds, localX, localY))
            {
                IRawElementProviderFragment? descendant = FindAtPoint(child, x, y);
                return descendant ?? CreateProvider(child);
            }
        }

        return Contains(node.Bounds, localX, localY) ? CreateProvider(node) : null;
    }

    private IRawElementProviderFragment? FindFocused(AccessibilityNodeSnapshot node)
    {
        if ((node.States & PlatformAccessibilityState.Focused) != 0)
        {
            return CreateProvider(node);
        }

        for (int i = 0; i < node.Children.Count; i++)
        {
            IRawElementProviderFragment? focused = FindFocused(node.Children[i]);
            if (focused is not null)
            {
                return focused;
            }
        }

        return null;
    }

    private WindowsUiaNative.NativePoint GetClientOrigin()
    {
        var origin = new WindowsUiaNative.NativePoint();
        _ = WindowsUiaNative.ClientToScreen(_transport.NativeHandle, ref origin);
        return origin;
    }

    private static int ControlType(PlatformAccessibilityRole role) => role switch
    {
        PlatformAccessibilityRole.Button => 50000,
        PlatformAccessibilityRole.TextBox => 50004,
        PlatformAccessibilityRole.Link => 50005,
        PlatformAccessibilityRole.Slider => 50015,
        PlatformAccessibilityRole.Text or PlatformAccessibilityRole.Heading or PlatformAccessibilityRole.LiveRegion => 50020,
        PlatformAccessibilityRole.Panel => 50033,
        _ => 50025
    };

    private static int FindChildIndex(IReadOnlyList<AccessibilityNodeSnapshot> children, Guid identity)
    {
        for (int i = 0; i < children.Count; i++)
        {
            if (children[i].StableId == identity)
            {
                return i;
            }
        }

        return -1;
    }

    private static bool Contains(AccessibilityRect rectangle, double x, double y)
        => rectangle.Width > 0 && rectangle.Height > 0 &&
            x >= rectangle.X && y >= rectangle.Y &&
            x < rectangle.X + rectangle.Width && y < rectangle.Y + rectangle.Height;
}
