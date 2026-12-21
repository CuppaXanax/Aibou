using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace Aibou.Platform.Linux;

[SuppressMessage("Security", "CA5392", Justification = "The native imports target the fixed system libdbus SONAME on Linux.")]
internal static unsafe partial class AtSpiDbusNative
{
    [StructLayout(LayoutKind.Explicit, Size = 128)]
    internal struct MessageIter
    {
        [FieldOffset(0)] private long _alignment;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Error
    {
        internal nint Name;
        internal nint Message;
        internal uint Dummy1;
        internal uint Dummy2;
        internal uint Dummy3;
        internal uint Dummy4;
        internal uint Dummy5;
        internal nint Padding;
    }

    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_bus_get_private")]
    internal static partial nint dbus_bus_get_private(int busType, Error* error);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_connection_get_address")]
    internal static partial byte* dbus_connection_get_address(nint connection);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_free")]
    internal static partial void dbus_free(void* memory);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_bus_register")]
    internal static partial byte dbus_bus_register(nint connection, Error* error);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_connection_open_private")]
    internal static partial nint dbus_connection_open_private(byte* address, Error* error);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_bus_get_unique_name")]
    internal static partial byte* dbus_bus_get_unique_name(nint connection);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_bus_request_name")]
    internal static partial int dbus_bus_request_name(nint connection, byte* name, uint flags, Error* error);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_error_init")]
    internal static partial void dbus_error_init(Error* error);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_error_is_set")]
    internal static partial byte dbus_error_is_set(Error* error);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_error_free")]
    internal static partial void dbus_error_free(Error* error);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_connection_set_exit_on_disconnect")]
    internal static partial void dbus_connection_set_exit_on_disconnect(nint connection, byte exitOnDisconnect);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_connection_add_filter")]
    internal static partial byte dbus_connection_add_filter(nint connection, nint function, nint userData, nint freeDataFunction);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_connection_remove_filter")]
    internal static partial void dbus_connection_remove_filter(nint connection, nint function, nint userData);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_connection_read_write_dispatch")]
    internal static partial byte dbus_connection_read_write_dispatch(nint connection, uint timeoutMilliseconds);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_connection_close")]
    internal static partial void dbus_connection_close(nint connection);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_connection_unref")]
    internal static partial void dbus_connection_unref(nint connection);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_connection_send")]
    internal static partial byte dbus_connection_send(nint connection, nint message, uint* serial);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_connection_flush")]
    internal static partial void dbus_connection_flush(nint connection);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_connection_send_with_reply_and_block")]
    internal static partial nint dbus_connection_send_with_reply_and_block(nint connection, nint message, int timeoutMilliseconds, Error* error);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_new_method_call")]
    internal static partial nint dbus_message_new_method_call(byte* destination, byte* path, byte* iface, byte* method);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_new_method_return")]
    internal static partial nint dbus_message_new_method_return(nint message);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_new_error")]
    internal static partial nint dbus_message_new_error(nint message, byte* name, byte* text);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_new_signal")]
    internal static partial nint dbus_message_new_signal(byte* path, byte* iface, byte* member);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_unref")]
    internal static partial void dbus_message_unref(nint message);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_get_type")]
    internal static partial int dbus_message_get_type(nint message);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_get_path")]
    internal static partial byte* dbus_message_get_path(nint message);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_get_interface")]
    internal static partial byte* dbus_message_get_interface(nint message);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_get_member")]
    internal static partial byte* dbus_message_get_member(nint message);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_iter_init")]
    internal static partial byte dbus_message_iter_init(nint message, MessageIter* iter);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_iter_init_append")]
    internal static partial void dbus_message_iter_init_append(nint message, MessageIter* iter);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_iter_get_arg_type")]
    internal static partial int dbus_message_iter_get_arg_type(MessageIter* iter);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_iter_get_basic")]
    internal static partial void dbus_message_iter_get_basic(MessageIter* iter, void* value);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_iter_recurse")]
    internal static partial void dbus_message_iter_recurse(MessageIter* iter, MessageIter* sub);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_iter_next")]
    internal static partial byte dbus_message_iter_next(MessageIter* iter);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_iter_open_container")]
    internal static partial byte dbus_message_iter_open_container(MessageIter* iter, byte type, byte* containedSignature, MessageIter* sub);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_iter_close_container")]
    internal static partial byte dbus_message_iter_close_container_native(MessageIter* iter, MessageIter* sub);
    [LibraryImport("libdbus-1.so.3", EntryPoint = "dbus_message_iter_append_basic")]
    internal static partial byte dbus_message_iter_append_basic(MessageIter* iter, byte type, void* value);

    internal static byte dbus_message_iter_close_container(nint _, MessageIter* iter, MessageIter* sub)
        => dbus_message_iter_close_container_native(iter, sub);
}
