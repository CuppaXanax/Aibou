using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Aibou.Platform.Windows;

[GeneratedComInterface]
[Guid("d6dd68d1-86fd-4332-8666-9abedea2d24c")]
internal partial interface IRawElementProviderSimple
{
    [PreserveSig] int get_ProviderOptions(out int options);
    [PreserveSig] int GetPatternProvider(int patternId, out nint provider);
    [PreserveSig] int GetPropertyValue(int propertyId, out UiaVariant value);
    [PreserveSig] int get_HostRawElementProvider(out nint provider);
}
