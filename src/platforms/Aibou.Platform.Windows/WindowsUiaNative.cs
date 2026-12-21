using System.Runtime.InteropServices;

namespace Aibou.Platform.Windows;

internal static unsafe partial class WindowsUiaNative
{
    internal const int ObjIdClient = -4;
    internal const int UiaRootObjectId = -25;
    internal const int ProviderOptionsServerSide = 1;
    internal const int ProviderOptionsUseComThreading = 0x20;
    internal const int InvokePatternId = 10000;
    internal const int ValuePatternId = 10002;
    internal const int ControlTypePropertyId = 30003;
    internal const int NamePropertyId = 30005;
    internal const int HasKeyboardFocusPropertyId = 30008;
    internal const int IsKeyboardFocusablePropertyId = 30009;
    internal const int IsEnabledPropertyId = 30010;
    internal const int AutomationIdPropertyId = 30011;
    internal const int IsControlElementPropertyId = 30016;
    internal const int IsContentElementPropertyId = 30017;
    internal const int LiveSettingPropertyId = 30135;
    internal const int EventObjectFocus = 0x8005;
    internal const int ChildIdSelf = 0;
    internal const int NotificationKindOther = 0;
    internal const int NotificationProcessingImportantMostRecent = 2;
    internal const int ErrorPointer = unchecked((int)0x80004003);
    internal const int ErrorNotAvailable = unchecked((int)0x80040201);
    internal const int ErrorAccessDenied = unchecked((int)0x80070005);
    internal const int ErrorFailure = unchecked((int)0x80004005);
    internal const int ErrorOutOfMemory = unchecked((int)0x8007000E);

    [LibraryImport("uiautomationcore.dll", EntryPoint = "UiaReturnRawElementProvider")]
    internal static partial nint ReturnRawElementProvider(nint hwnd, nuint wParam, nint lParam, nint provider);

    [LibraryImport("uiautomationcore.dll", EntryPoint = "UiaHostProviderFromHwnd")]
    internal static partial int HostProviderFromHwnd(nint hwnd, out nint provider);

    [LibraryImport("uiautomationcore.dll", EntryPoint = "UiaRaiseNotificationEvent")]
    internal static partial int RaiseNotificationEvent(nint provider, int notificationKind, int processing, nint displayString, nint activityId);

    [LibraryImport("oleaut32.dll", EntryPoint = "SafeArrayCreateVector")]
    internal static partial nint SafeArrayCreateVector(ushort variantType, int lowerBound, uint elementCount);

    [LibraryImport("oleaut32.dll", EntryPoint = "SafeArrayPutElement")]
    internal static partial int SafeArrayPutElement(nint safeArray, int* index, int* value);

    [LibraryImport("oleaut32.dll", EntryPoint = "SafeArrayPutElement")]
    internal static partial int SafeArrayPutElement(nint safeArray, int* index, double* value);

    [LibraryImport("oleaut32.dll", EntryPoint = "SafeArrayDestroy")]
    internal static partial int SafeArrayDestroy(nint safeArray);

    [LibraryImport("user32.dll", EntryPoint = "ClientToScreen", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool ClientToScreen(nint hwnd, ref NativePoint point);

    [LibraryImport("user32.dll", EntryPoint = "SetFocus")]
    internal static partial nint SetFocus(nint hwnd);

    [LibraryImport("user32.dll", EntryPoint = "NotifyWinEvent")]
    internal static partial void NotifyWinEvent(int eventId, nint hwnd, int objectId, int childId);

    [StructLayout(LayoutKind.Sequential)]
    internal struct NativePoint
    {
        internal int X;
        internal int Y;
    }
}
