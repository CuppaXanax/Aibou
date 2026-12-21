using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Aibou.Platform.Windows;

[GeneratedComInterface]
[Guid("620ce2a5-ab8f-40a9-86cb-de3c75599b58")]
internal partial interface IRawElementProviderFragmentRoot : IRawElementProviderFragment
{
    [PreserveSig] int ElementProviderFromPoint(double x, double y, out IRawElementProviderFragment? provider);
    [PreserveSig] int GetFocus(out IRawElementProviderFragment? provider);
}
