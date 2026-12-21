using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Aibou.Platform.Windows;

[GeneratedComInterface]
[Guid("f7063da8-8359-439c-9297-bbc5299a7d87")]
internal partial interface IRawElementProviderFragment : IRawElementProviderSimple
{
    [PreserveSig] int Navigate(int direction, out IRawElementProviderFragment? provider);
    [PreserveSig] int GetRuntimeId(out nint runtimeId);
    [PreserveSig] int get_BoundingRectangle(out UiaRect rectangle);
    [PreserveSig] int GetEmbeddedFragmentRoots(out nint roots);
    [PreserveSig] int SetFocus();
    [PreserveSig] int get_FragmentRoot(out IRawElementProviderFragmentRoot? root);
}
