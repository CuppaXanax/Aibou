using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Aibou.Platform.Windows;

[GeneratedComInterface]
[Guid("c7935180-6fb3-4201-b174-7df73adbf64a")]
internal partial interface IValueProvider
{
    [PreserveSig] int SetValue([MarshalAs(UnmanagedType.BStr)] string value);
    [PreserveSig] int get_Value([MarshalAs(UnmanagedType.BStr)] out string value);
    [PreserveSig] int get_IsReadOnly([MarshalAs(UnmanagedType.Bool)] out bool value);
}
