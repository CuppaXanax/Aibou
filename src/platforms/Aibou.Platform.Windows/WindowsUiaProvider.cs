using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Aibou.Platform;

namespace Aibou.Platform.Windows;

[GeneratedComClass]
internal sealed unsafe partial class WindowsUiaNodeProvider :
    IRawElementProviderFragmentRoot,
    IInvokeProvider,
    IValueProvider
{
    private readonly WindowsAccessibilityTransport _transport;
    private readonly AccessibilityNodeSnapshot _node;
    private readonly ulong _treeVersion;
    private readonly WindowsUiaNodeProvider? _parent;
    private readonly WindowsUiaNodeProvider? _fragmentRoot;

    internal WindowsUiaNodeProvider(
        WindowsAccessibilityTransport transport,
        AccessibilityNodeSnapshot node,
        ulong treeVersion,
        WindowsUiaNodeProvider? parent = null,
        WindowsUiaNodeProvider? fragmentRoot = null)
    {
        _transport = transport;
        _node = node;
        _treeVersion = treeVersion;
        _parent = parent;
        _fragmentRoot = fragmentRoot ?? this;
    }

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
        if (patternId == WindowsUiaNative.InvokePatternId &&
            (_node.Actions & PlatformAccessibilityAction.Invoke) != 0)
        {
            provider = (nint)ComInterfaceMarshaller<IInvokeProvider>.ConvertToUnmanaged(this);
        }
        else if (patternId == WindowsUiaNative.ValuePatternId &&
            (_node.Role == PlatformAccessibilityRole.TextBox ||
             (_node.Actions & PlatformAccessibilityAction.SetValue) != 0))
        {
            provider = (nint)ComInterfaceMarshaller<IValueProvider>.ConvertToUnmanaged(this);
        }

        return 0;
    }

    [PreserveSig]
    public int GetPropertyValue(int propertyId, out UiaVariant value)
    {
        value = propertyId switch
        {
            WindowsUiaNative.ControlTypePropertyId => UiaVariant.FromInt(ControlType),
            WindowsUiaNative.NamePropertyId => UiaVariant.FromString(
                string.IsNullOrEmpty(_node.Label) ? _node.Value : _node.Label),
            WindowsUiaNative.AutomationIdPropertyId => UiaVariant.FromString(_node.Id),
            WindowsUiaNative.HasKeyboardFocusPropertyId => UiaVariant.FromBool(
                (_node.States & PlatformAccessibilityState.Focused) != 0),
            WindowsUiaNative.IsKeyboardFocusablePropertyId => UiaVariant.FromBool(
                (_node.Actions & PlatformAccessibilityAction.Focus) != 0),
            WindowsUiaNative.IsEnabledPropertyId => UiaVariant.FromBool(
                (_node.States & PlatformAccessibilityState.Disabled) == 0),
            WindowsUiaNative.IsControlElementPropertyId => UiaVariant.FromBool(true),
            WindowsUiaNative.IsContentElementPropertyId => UiaVariant.FromBool(
                _node.Role is not PlatformAccessibilityRole.Panel),
            WindowsUiaNative.LiveSettingPropertyId => UiaVariant.FromInt((int)_node.Politeness),
            _ => default
        };
        return 0;
    }

    [PreserveSig]
    public int get_HostRawElementProvider(out nint provider)
        => WindowsUiaNative.HostProviderFromHwnd(_transport.NativeHandle, out provider);

    [PreserveSig]
    public int Navigate(int direction, out IRawElementProviderFragment? provider)
    {
        provider = null;
        switch (direction)
        {
            case 0:
                provider = _parent;
                break;
            case 3:
                if (_node.Children.Count > 0)
                {
                    provider = CreateChild(0);
                }
                break;
            case 4:
                if (_node.Children.Count > 0)
                {
                    provider = CreateChild(_node.Children.Count - 1);
                }
                break;
            case 1:
            case 2:
                if (_parent is not null)
                {
                    int index = FindSiblingIndex(_parent._node.Children, _node.StableId);
                    int siblingIndex = direction == 1 ? index + 1 : index - 1;
                    if ((uint)siblingIndex < (uint)_parent._node.Children.Count)
                    {
                        provider = _parent.CreateChild(siblingIndex);
                    }
                }
                break;
        }

        return 0;
    }

    [PreserveSig]
    public unsafe int GetRuntimeId(out nint runtimeId)
    {
        const int runtimeIdLength = 6;
        const int stableIdByteLength = 16;
        runtimeId = WindowsUiaNative.SafeArrayCreateVector(3, 0, runtimeIdLength);
        if (runtimeId == nint.Zero)
        {
            return unchecked((int)0x8007000E);
        }

        Span<int> values = stackalloc int[runtimeIdLength];
        Span<byte> identity = stackalloc byte[stableIdByteLength];
        _node.StableId.TryWriteBytes(identity);
        values[0] = -1;
        values[1] = unchecked((int)_transport.NativeHandle);
        for (int i = 0; i < 4; i++)
        {
            values[i + 2] = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(identity.Slice(i * 4, 4));
        }
        for (int i = 0; i < values.Length; i++)
        {
            int index = i;
            int item = values[i];
            if (WindowsUiaNative.SafeArrayPutElement(runtimeId, &index, &item) < 0)
            {
                int destroyResult = WindowsUiaNative.SafeArrayDestroy(runtimeId);
                _ = destroyResult;
                runtimeId = nint.Zero;
                return unchecked((int)0x80004005);
            }
        }

        return 0;
    }

    [PreserveSig]
    public int get_BoundingRectangle(out UiaRect rectangle)
    {
        WindowsUiaNative.NativePoint origin = GetClientOrigin();
        double scale = _transport.DpiScale;
        rectangle = new UiaRect
        {
            Left = origin.X + _node.Bounds.X * scale,
            Top = origin.Y + _node.Bounds.Y * scale,
            Width = _node.Bounds.Width * scale,
            Height = _node.Bounds.Height * scale
        };
        return 0;
    }

    [PreserveSig]
    public int GetEmbeddedFragmentRoots(out nint roots)
    {
        roots = nint.Zero;
        return 0;
    }

    [PreserveSig]
    public int SetFocus()
    {
        if ((_node.Actions & PlatformAccessibilityAction.Focus) == 0 ||
            (_node.States & PlatformAccessibilityState.Disabled) != 0)
        {
            return unchecked((int)0x80070005);
        }

        _transport.FocusWindow();
        if (!_transport.PerformAction(_node, _treeVersion, PlatformAccessibilityAction.Focus, null))
        {
            return unchecked((int)0x80004005);
        }

        _transport.NotifyFocusChanged();
        return 0;
    }

    [PreserveSig]
    public int get_FragmentRoot(out IRawElementProviderFragmentRoot? root)
    {
        root = _fragmentRoot;
        return 0;
    }

    [PreserveSig]
    public int ElementProviderFromPoint(double x, double y, out IRawElementProviderFragment? provider)
    {
        provider = FindAtPoint(_node, x, y);
        return 0;
    }

    [PreserveSig]
    public int GetFocus(out IRawElementProviderFragment? provider)
    {
        provider = FindFocused(_node);
        return 0;
    }

    [PreserveSig]
    public int Invoke()
    {
        if ((_node.Actions & PlatformAccessibilityAction.Invoke) == 0 ||
            (_node.States & PlatformAccessibilityState.Disabled) != 0)
        {
            return unchecked((int)0x80070005);
        }

        return _transport.PerformAction(_node, _treeVersion, PlatformAccessibilityAction.Invoke, null)
            ? 0
            : unchecked((int)0x80004005);
    }

    [PreserveSig]
    public int SetValue(string value)
    {
        if ((_node.Actions & PlatformAccessibilityAction.SetValue) == 0 ||
            (_node.States & (PlatformAccessibilityState.Disabled | PlatformAccessibilityState.ReadOnly)) != 0)
        {
            return unchecked((int)0x80070005);
        }

        return _transport.PerformAction(_node, _treeVersion, PlatformAccessibilityAction.SetValue, value)
            ? 0
            : unchecked((int)0x80004005);
    }

    [PreserveSig]
    public int get_Value(out string value)
    {
        value = _node.Value;
        return 0;
    }

    [PreserveSig]
    public int get_IsReadOnly(out bool value)
    {
        value = (_node.Actions & PlatformAccessibilityAction.SetValue) == 0 ||
            (_node.States & PlatformAccessibilityState.ReadOnly) != 0;
        return 0;
    }

    private int ControlType => _node.Role switch
    {
        PlatformAccessibilityRole.Button => 50000,
        PlatformAccessibilityRole.TextBox => 50004,
        PlatformAccessibilityRole.Link => 50005,
        PlatformAccessibilityRole.Slider => 50015,
        PlatformAccessibilityRole.Text or PlatformAccessibilityRole.Heading or PlatformAccessibilityRole.LiveRegion => 50020,
        PlatformAccessibilityRole.Panel => 50033,
        _ => 50025
    };

    private WindowsUiaNodeProvider CreateChild(int index)
        => new(_transport, _node.Children[index], _treeVersion, this, _fragmentRoot);

    private WindowsUiaNodeProvider? FindAtPoint(AccessibilityNodeSnapshot node, double x, double y)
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
                var childProvider = new WindowsUiaNodeProvider(
                    _transport,
                    child,
                    _treeVersion,
                    this,
                    _fragmentRoot);
                return childProvider.FindAtPoint(child, x, y) ?? childProvider;
            }
        }

        return Contains(node.Bounds, localX, localY) ? this : null;
    }

    private WindowsUiaNodeProvider? FindFocused(AccessibilityNodeSnapshot node)
    {
        if ((_node.StableId == node.StableId) &&
            (node.States & PlatformAccessibilityState.Focused) != 0)
        {
            return this;
        }

        for (int i = 0; i < node.Children.Count; i++)
        {
            AccessibilityNodeSnapshot child = node.Children[i];
            if ((child.States & PlatformAccessibilityState.Focused) != 0)
            {
                return new WindowsUiaNodeProvider(_transport, child, _treeVersion, this, _fragmentRoot);
            }

            WindowsUiaNodeProvider? nested = new WindowsUiaNodeProvider(
                _transport,
                child,
                _treeVersion,
                this,
                _fragmentRoot).FindFocused(child);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private static int FindSiblingIndex(IReadOnlyList<AccessibilityNodeSnapshot> siblings, Guid identity)
    {
        for (int i = 0; i < siblings.Count; i++)
        {
            if (siblings[i].StableId == identity)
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

    private WindowsUiaNative.NativePoint GetClientOrigin()
    {
        var origin = new WindowsUiaNative.NativePoint();
        _ = WindowsUiaNative.ClientToScreen(_transport.NativeHandle, ref origin);
        return origin;
    }
}
