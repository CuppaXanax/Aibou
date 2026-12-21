using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Aibou.Platform.Windows;

[GeneratedComClass]
internal sealed partial class WindowsUiaRootProvider :
    IRawElementProviderSimple,
    IRawElementProviderFragment,
    IRawElementProviderFragmentRoot
{
    private readonly WindowsUiaNodeProvider _nodeProvider;

    internal WindowsUiaRootProvider(WindowsAccessibilityTransport transport, Guid rootStableId, long attachmentGeneration)
    {
        RootStableId = rootStableId;
        AttachmentGeneration = attachmentGeneration;
        _nodeProvider = new WindowsUiaNodeProvider(transport, rootStableId, attachmentGeneration, isWindowRootNode: true);
    }

    internal Guid RootStableId { get; }
    internal long AttachmentGeneration { get; }
    internal bool IsAvailable => _nodeProvider.IsAvailable;

    [PreserveSig]
    public int get_ProviderOptions(out int options) => _nodeProvider.get_ProviderOptions(out options);

    [PreserveSig]
    public int GetPatternProvider(int patternId, out nint provider)
        => _nodeProvider.GetPatternProvider(patternId, out provider);

    [PreserveSig]
    public int GetPropertyValue(int propertyId, nint value)
        => _nodeProvider.GetPropertyValue(propertyId, value);

    [PreserveSig]
    public int get_HostRawElementProvider(out nint provider)
        => _nodeProvider.get_HostRawElementProvider(out provider);

    [PreserveSig]
    public int Navigate(int direction, out IRawElementProviderFragment? provider)
        => _nodeProvider.Navigate(direction, out provider);

    [PreserveSig]
    public int GetRuntimeId(out nint runtimeId)
        => _nodeProvider.GetRuntimeId(out runtimeId);

    [PreserveSig]
    public int get_BoundingRectangle(out UiaRect rectangle)
        => _nodeProvider.get_BoundingRectangle(out rectangle);

    [PreserveSig]
    public int GetEmbeddedFragmentRoots(out nint roots)
        => _nodeProvider.GetEmbeddedFragmentRoots(out roots);

    [PreserveSig]
    public int SetFocus()
        => _nodeProvider.SetFocus();

    [PreserveSig]
    public int get_FragmentRoot(out IRawElementProviderFragmentRoot? root)
        => _nodeProvider.get_FragmentRoot(out root);

    [PreserveSig]
    public int ElementProviderFromPoint(double x, double y, out IRawElementProviderFragment? provider)
        => _nodeProvider.ElementProviderFromPoint(x, y, out provider);

    [PreserveSig]
    public int GetFocus(out IRawElementProviderFragment? provider)
        => _nodeProvider.GetFocusedElement(out provider);
}
