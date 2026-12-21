using Aibou.Platform;
using Aibou.Platform.Linux;
using Aibou.Core.Hosting;
using System.Runtime.InteropServices;
using System.Text;
using Xunit;
using MessageIter = Aibou.Platform.Linux.AtSpiDbusNative.MessageIter;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class LinuxAccessibilityTransportTests
{
    private static readonly Guid RootId = Guid.Parse("3f00e9d8-38d5-4db4-bf18-5c0dbff2de11");
    private static readonly Guid TextBoxId = Guid.Parse("aa33f720-142a-4264-8e80-c842aecc9e94");

    [Fact]
    public void LinuxPlatform_RegistersAccessibilityTransport_AndHeadlessModeFailsGracefully()
    {
        using var subsystem = new LinuxPlatformSubsystem(new WindowOptions(), windowless: true);

        Assert.False(subsystem.AccessibilityTransport.Attach(
            CreateTree(),
            static _ => true,
            static _ => true));
        Assert.False(subsystem.AccessibilityTransport.Announce(new AccessibilityAnnouncement("hello", PlatformAccessibilityPoliteness.Polite)));

        var builder = AibouHostBuilder.Create();
        builder.AddSingleton(new AibouRunOptions { Mode = AibouRunMode.Verify });
        builder.UseLinuxPlatform();
        using IAibouHost host = builder.Build();
        LinuxPlatformSubsystem registered = host.Services.GetRequiredService<LinuxPlatformSubsystem>();
        Assert.Same(registered.AccessibilityTransport, host.Services.GetRequiredService<IPlatformAccessibilityTransport>());
    }

    [Fact]
    public void Transport_RoutesTreeActionsAnnouncementsAndDetachLifecycle()
    {
        using var host = new FakeAtSpiHost();
        using var transport = new LinuxAccessibilityTransport(enabled: true, host);
        var actions = new List<AccessibilityActionRequest>();
        Func<AccessibilityActionRequest, bool> actionHandler = request =>
        {
            actions.Add(request);
            return true;
        };
        Func<AccessibilityTextEditEvent, bool> textHandler = static _ => true;
        AccessibilityTreeSnapshot initial = CreateTree();

        Assert.True(transport.Attach(initial, actionHandler, textHandler));
        Assert.Same(initial, host.Tree);
        Assert.True(host.InvokeAction(new AccessibilityActionRequest(
            initial.Version,
            TextBoxId,
            PlatformAccessibilityAction.Focus)));
        Assert.Single(actions);
        Assert.Equal(TextBoxId, actions[0].StableId);

        AccessibilityTreeSnapshot replacement = CreateTree(version: 2);
        host.UpdateResult = false;
        Assert.False(transport.UpdateTree(replacement));
        Assert.Same(initial, host.Tree);
        host.UpdateResult = true;
        Assert.True(transport.UpdateTree(replacement));
        Assert.Same(replacement, host.Tree);
        Assert.True(transport.Announce(new AccessibilityAnnouncement("Saved", PlatformAccessibilityPoliteness.Assertive)));
        Assert.Equal("Saved", host.LastAnnouncement.Text);
        Assert.Equal(PlatformAccessibilityPoliteness.Assertive, host.LastAnnouncement.Politeness);

        transport.Detach();
        Assert.Equal(1, host.DetachCount);
        Assert.Null(host.ActionHandler);
        Assert.Null(host.TextEditHandler);
        Assert.False(transport.UpdateTree(replacement));
    }

    [Fact]
    public void Transport_FailureAndTextInputSessionsAreAtomicAndPreserveComposition()
    {
        using var host = new FakeAtSpiHost { AttachResult = false };
        int starts = 0;
        int updates = 0;
        int stops = 0;
        bool allowStart = false;
        var edits = new List<AccessibilityTextEditEvent>();
        using var transport = new LinuxAccessibilityTransport(
            enabled: true,
            host,
            _ => { starts++; return allowStart; },
            _ => updates++,
            () => stops++);
        Func<AccessibilityActionRequest, bool> actionHandler = static _ => true;
        Func<AccessibilityTextEditEvent, bool> textHandler = edit =>
        {
            edits.Add(edit);
            return true;
        };
        AccessibilityTreeSnapshot tree = CreateTree();

        Assert.False(transport.Attach(tree, actionHandler, textHandler));
        Assert.Equal(1, host.DetachCount);
        Assert.Null(host.ActionHandler);

        host.AttachResult = true;
        Assert.True(transport.Attach(tree, actionHandler, textHandler));
        var session = new AccessibilityTextInputSnapshot(
            tree.Version,
            TextBoxId,
            "abc",
            1,
            1,
            string.Empty,
            0,
            0,
            new AccessibilityRect(2, 3, 1, 16));
        Assert.False(transport.BeginTextInput(session));
        allowStart = true;
        Assert.True(transport.BeginTextInput(session));
        Assert.Equal(2, starts);

        transport.OnTextEditing("候", 0, 1);
        Assert.Equal("候", edits[^1].CompositionText);
        Assert.Equal(0, edits[^1].CompositionStart);
        Assert.Equal(1, edits[^1].CompositionLength);
        Assert.Equal(AccessibilityTextEditKind.Update, edits[^1].Kind);
        transport.OnTextEditing("🙂x", 1, 1);
        Assert.Equal(2, edits[^1].CompositionStart);
        Assert.Equal(1, edits[^1].CompositionLength);
        transport.OnTextInput("é🙂");
        Assert.Equal("aé🙂c", edits[^1].Text);
        Assert.Equal(4, edits[^1].SelectionStart);
        Assert.Equal(AccessibilityTextEditKind.Commit, edits[^1].Kind);

        Assert.True(transport.UpdateTextInput(session with
        {
            Text = "aé🙂c",
            SelectionStart = 4,
            SelectionLength = 0,
            CaretBounds = new AccessibilityRect(8, 3, 1, 16)
        }));
        Assert.Equal(1, updates);
        transport.EndTextInput(TextBoxId);
        Assert.Equal(1, stops);
        Assert.Null(host.ActiveTextInput);
    }

    [Fact]
    public void Transport_PumpHasNoSteadyStateAllocations()
    {
        using var host = new FakeAtSpiHost();
        using var transport = new LinuxAccessibilityTransport(enabled: true, host);
        Assert.True(transport.Attach(CreateTree(), static _ => true, static _ => true));

        AllocationGate.AssertZeroAllocation(transport.Pump, warmupFrames: 20, measuredFrames: 100);
        Assert.Equal(120, host.PumpCount);
    }

    [Fact]
    public void AtSpiProtocol_MapsRolesAndStateWordsToProtocolValues()
    {
        Assert.Equal(39u, LinuxAtSpiProtocol.GetRole(PlatformAccessibilityRole.Panel));
        Assert.Equal(43u, LinuxAtSpiProtocol.GetRole(PlatformAccessibilityRole.Button));
        Assert.Equal(51u, LinuxAtSpiProtocol.GetRole(PlatformAccessibilityRole.Slider));
        Assert.Equal(61u, LinuxAtSpiProtocol.GetRole(PlatformAccessibilityRole.Text));
        Assert.Equal(79u, LinuxAtSpiProtocol.GetRole(PlatformAccessibilityRole.TextBox));
        Assert.Equal(83u, LinuxAtSpiProtocol.GetRole(PlatformAccessibilityRole.Heading));
        Assert.Equal(88u, LinuxAtSpiProtocol.GetRole(PlatformAccessibilityRole.Link));
        Assert.Equal(99u, LinuxAtSpiProtocol.GetRole(PlatformAccessibilityRole.LiveRegion));
        Assert.Equal(67u, LinuxAtSpiProtocol.GetRole(PlatformAccessibilityRole.None));
        Assert.Equal(67u, LinuxAtSpiProtocol.GetRole((PlatformAccessibilityRole)int.MaxValue));

        var state = LinuxAtSpiProtocol.GetStateWords(
            PlatformAccessibilityState.Focused |
            PlatformAccessibilityState.Checked |
            PlatformAccessibilityState.Expanded |
            PlatformAccessibilityState.Busy |
            PlatformAccessibilityState.Required |
            PlatformAccessibilityState.Invalid |
            PlatformAccessibilityState.ReadOnly,
            PlatformAccessibilityAction.Focus,
            PlatformAccessibilityRole.TextBox);
        Assert.Equal((1u << 25) | (1u << 30) | (1u << 4) | (1u << 10) |
            (1u << 11) | (1u << 12) | (1u << 8) | (1u << 24) | (1u << 3), state.Low);
        Assert.Equal((1u << 1) | (1u << 4) | (1u << 6) | (1u << 11), state.High);

        var disabled = LinuxAtSpiProtocol.GetStateWords(
            PlatformAccessibilityState.Disabled,
            PlatformAccessibilityAction.None,
            PlatformAccessibilityRole.Button);
        Assert.Equal((1u << 25) | (1u << 30), disabled.Low);
        Assert.Equal(0u, disabled.High);
    }

    [Fact]
    public async Task AtSpiDbusHost_ExportsAndAnswersTreeQueriesOnARealAccessibilityBusWhenOptedIn()
    {
        if (!OperatingSystem.IsLinux() ||
            Environment.GetEnvironmentVariable("AIBOU_ATSPI_SMOKE") != "1")
        {
            return;
        }

        using var host = new LinuxAtSpiDbusHost();
        AccessibilityTreeSnapshot tree = CreateTree();
        Assert.True(host.TryAttach(tree, static _ => true, static _ => true));

        using var cancellation = new CancellationTokenSource();
        Task pump = Task.Run(() =>
        {
            while (!cancellation.IsCancellationRequested)
            {
                host.Pump();
                Thread.Yield();
            }
        });
        try
        {
            using AccessibilityBusClient client = AccessibilityBusClient.Connect();
            Assert.Equal("Main", client.CallString(host.UniqueBusName, RootPath, "GetName"));
            Assert.Equal(39u, client.CallUInt32(host.UniqueBusName, RootPath, "GetRole"));
            Assert.Empty(
                client.CallString(host.UniqueBusName, RootPath, "GetApplicationBusAddress", "org.a11y.atspi.Application"));
            Assert.Equal(1, client.CallInt32(host.UniqueBusName, RootPath, "GetChildCount"));
            var desktopParent = client.CallObjectReference(host.UniqueBusName, RootPath, "GetParent");
            Assert.NotEqual(host.UniqueBusName, desktopParent.BusName);
            Assert.NotEqual("/org/a11y/atspi/null", desktopParent.Path);
            Assert.NotEqual(67u, client.CallUInt32(desktopParent.BusName, desktopParent.Path, "GetRole"));

            var child = client.CallObjectReference(
                host.UniqueBusName,
                RootPath,
                "GetChildAtIndex",
                appendIndex: true);
            Assert.Equal(host.UniqueBusName, child.BusName);
            Assert.Equal("/org/a11y/atspi/accessible/root/" + TextBoxId.ToString("N"), child.Path);
            Assert.Equal("Search", client.CallString(child.BusName, child.Path, "GetName"));
            Assert.Equal(79u, client.CallUInt32(child.BusName, child.Path, "GetRole"));
            Assert.Equal("focus", client.CallString(child.BusName, child.Path, "GetName", "org.a11y.atspi.Action", 0));
            Assert.Empty(client.CallString(child.BusName, child.Path, "GetName", "org.a11y.atspi.Action", 1));

            var parent = client.CallObjectReference(child.BusName, child.Path, "GetParent");
            Assert.Equal(host.UniqueBusName, parent.BusName);
            Assert.Equal(RootPath, parent.Path);
        }
        finally
        {
            cancellation.Cancel();
            await pump.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private const string RootPath = "/org/a11y/atspi/accessible/root";

    private static AccessibilityTreeSnapshot CreateTree(ulong version = 1)
    {
        var textBox = new AccessibilityNodeSnapshot(
            TextBoxId,
            "search",
            PlatformAccessibilityRole.TextBox,
            "Search",
            "abc",
            PlatformAccessibilityState.Focused,
            PlatformAccessibilityAction.Focus | PlatformAccessibilityAction.SetValue,
            new AccessibilityRect(0, 0, 120, 24),
            0,
            PlatformAccessibilityPoliteness.Off);
        var root = new AccessibilityNodeSnapshot(
            RootId,
            "root",
            PlatformAccessibilityRole.Panel,
            "Main",
            string.Empty,
            PlatformAccessibilityState.None,
            PlatformAccessibilityAction.None,
            new AccessibilityRect(0, 0, 800, 600),
            0,
            PlatformAccessibilityPoliteness.Off,
            [textBox]);
        return new AccessibilityTreeSnapshot(version, root);
    }

    private sealed unsafe class AccessibilityBusClient : IDisposable
    {
        private const byte TypeInt32 = (byte)'i';
        private const byte TypeUInt32 = (byte)'u';
        private const byte TypeString = (byte)'s';
        private const byte TypeObjectPath = (byte)'o';
        private const byte TypeStruct = (byte)'r';
        private readonly nint _connection;

        private AccessibilityBusClient(nint connection)
        {
            _connection = connection;
        }

        public static AccessibilityBusClient Connect()
        {
            AtSpiDbusNative.Error error = default;
            AtSpiDbusNative.dbus_error_init(&error);
            nint session = AtSpiDbusNative.dbus_bus_get_private(0, &error);
            Assert.NotEqual(nint.Zero, session);
            try
            {
                nint addressReply = Call(
                    session,
                    "org.a11y.Bus",
                    "/org/a11y/bus",
                    "org.a11y.Bus",
                    "GetAddress");
                string address;
                try
                {
                    address = ReadString(addressReply);
                }
                finally
                {
                    AtSpiDbusNative.dbus_message_unref(addressReply);
                }

                byte[] addressBytes = Utf8(address);
                nint connection;
                fixed (byte* addressPointer = addressBytes)
                {
                    AtSpiDbusNative.dbus_error_init(&error);
                    connection = AtSpiDbusNative.dbus_connection_open_private(addressPointer, &error);
                }
                Assert.NotEqual(nint.Zero, connection);
                AtSpiDbusNative.dbus_error_init(&error);
                Assert.NotEqual(0, AtSpiDbusNative.dbus_bus_register(connection, &error));
                return new AccessibilityBusClient(connection);
            }
            finally
            {
                AtSpiDbusNative.dbus_connection_close(session);
                AtSpiDbusNative.dbus_connection_unref(session);
                AtSpiDbusNative.dbus_error_free(&error);
            }
        }

        public string CallString(
            string destination,
            string path,
            string method,
            string iface = "org.a11y.atspi.Accessible",
            int? index = null)
        {
            nint reply = Call(destination, path, iface, method, index);
            try
            {
                return ReadString(reply);
            }
            finally
            {
                AtSpiDbusNative.dbus_message_unref(reply);
            }
        }

        public int CallInt32(string destination, string path, string method)
        {
            nint reply = Call(destination, path, "org.a11y.atspi.Accessible", method);
            try
            {
                MessageIter iter = ReadFirstArgument(reply, TypeInt32);
                int value = 0;
                AtSpiDbusNative.dbus_message_iter_get_basic(&iter, &value);
                return value;
            }
            finally
            {
                AtSpiDbusNative.dbus_message_unref(reply);
            }
        }

        public uint CallUInt32(string destination, string path, string method)
        {
            nint reply = Call(destination, path, "org.a11y.atspi.Accessible", method);
            try
            {
                MessageIter iter = ReadFirstArgument(reply, TypeUInt32);
                uint value = 0;
                AtSpiDbusNative.dbus_message_iter_get_basic(&iter, &value);
                return value;
            }
            finally
            {
                AtSpiDbusNative.dbus_message_unref(reply);
            }
        }

        public (string BusName, string Path) CallObjectReference(
            string destination,
            string path,
            string method,
            bool appendIndex = false)
        {
            nint request = NewCall(destination, path, "org.a11y.atspi.Accessible", method);
            try
            {
                if (appendIndex)
                {
                    MessageIter requestIter = default;
                    AtSpiDbusNative.dbus_message_iter_init_append(request, &requestIter);
                    int index = 0;
                    Assert.NotEqual(
                        0,
                        AtSpiDbusNative.dbus_message_iter_append_basic(&requestIter, TypeInt32, &index));
                }
                nint reply = Send(request);
                try
                {
                    MessageIter iter = ReadFirstArgument(reply, TypeStruct);
                    MessageIter structure = default;
                    AtSpiDbusNative.dbus_message_iter_recurse(&iter, &structure);
                    byte* busName = null;
                    AtSpiDbusNative.dbus_message_iter_get_basic(&structure, &busName);
                    Assert.NotEqual(0, AtSpiDbusNative.dbus_message_iter_next(&structure));
                    Assert.Equal(TypeObjectPath, AtSpiDbusNative.dbus_message_iter_get_arg_type(&structure));
                    byte* objectPath = null;
                    AtSpiDbusNative.dbus_message_iter_get_basic(&structure, &objectPath);
                    return (
                        Marshal.PtrToStringUTF8((nint)busName)!,
                        Marshal.PtrToStringUTF8((nint)objectPath)!);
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

        public void Dispose()
        {
            AtSpiDbusNative.dbus_connection_close(_connection);
            AtSpiDbusNative.dbus_connection_unref(_connection);
        }

        private nint Call(string destination, string path, string iface, string method, int? index = null)
        {
            nint request = NewCall(destination, path, iface, method);
            try
            {
                if (index is int value)
                {
                    MessageIter iter = default;
                    AtSpiDbusNative.dbus_message_iter_init_append(request, &iter);
                    Assert.NotEqual(0, AtSpiDbusNative.dbus_message_iter_append_basic(&iter, TypeInt32, &value));
                }
                return Send(request);
            }
            finally
            {
                AtSpiDbusNative.dbus_message_unref(request);
            }
        }

        private nint Send(nint request)
        {
            AtSpiDbusNative.Error error = default;
            AtSpiDbusNative.dbus_error_init(&error);
            nint reply = AtSpiDbusNative.dbus_connection_send_with_reply_and_block(
                _connection,
                request,
                5000,
                &error);
            AtSpiDbusNative.dbus_error_free(&error);
            Assert.NotEqual(nint.Zero, reply);
            Assert.Equal(2, AtSpiDbusNative.dbus_message_get_type(reply));
            return reply;
        }

        private static nint Call(nint connection, string destination, string path, string iface, string method)
        {
            nint request = NewCall(destination, path, iface, method);
            try
            {
                AtSpiDbusNative.Error error = default;
                AtSpiDbusNative.dbus_error_init(&error);
                nint reply = AtSpiDbusNative.dbus_connection_send_with_reply_and_block(
                    connection,
                    request,
                    5000,
                    &error);
                AtSpiDbusNative.dbus_error_free(&error);
                Assert.NotEqual(nint.Zero, reply);
                Assert.Equal(2, AtSpiDbusNative.dbus_message_get_type(reply));
                return reply;
            }
            finally
            {
                AtSpiDbusNative.dbus_message_unref(request);
            }
        }

        private static nint NewCall(string destination, string path, string iface, string method)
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
                return AtSpiDbusNative.dbus_message_new_method_call(
                    destinationPointer,
                    pathPointer,
                    ifacePointer,
                    methodPointer);
            }
        }

        private static MessageIter ReadFirstArgument(nint message, byte type)
        {
            MessageIter iter = default;
            Assert.NotEqual(0, AtSpiDbusNative.dbus_message_iter_init(message, &iter));
            Assert.Equal(type, AtSpiDbusNative.dbus_message_iter_get_arg_type(&iter));
            return iter;
        }

        private static string ReadString(nint message)
        {
            MessageIter iter = ReadFirstArgument(message, TypeString);
            byte* value = null;
            AtSpiDbusNative.dbus_message_iter_get_basic(&iter, &value);
            return Marshal.PtrToStringUTF8((nint)value)!;
        }

        private static byte[] Utf8(string value)
            => Encoding.UTF8.GetBytes(value + '\0');
    }

    private sealed class FakeAtSpiHost : ILinuxAtSpiHost
    {
        private bool _disposed;
        public bool AttachResult { get; set; } = true;
        public bool UpdateResult { get; set; } = true;
        public AccessibilityTreeSnapshot? Tree { get; private set; }
        public AccessibilityTextInputSnapshot? ActiveTextInput { get; private set; }
        public AccessibilityAnnouncement LastAnnouncement { get; private set; }
        public Func<AccessibilityActionRequest, bool>? ActionHandler { get; private set; }
        public Func<AccessibilityTextEditEvent, bool>? TextEditHandler { get; private set; }
        public int DetachCount { get; private set; }
        public int PumpCount { get; private set; }

        public bool TryAttach(
            AccessibilityTreeSnapshot tree,
            Func<AccessibilityActionRequest, bool> actionHandler,
            Func<AccessibilityTextEditEvent, bool> textEditHandler)
        {
            if (!AttachResult)
            {
                return false;
            }
            Tree = tree;
            ActionHandler = actionHandler;
            TextEditHandler = textEditHandler;
            return true;
        }

        public bool UpdateTree(AccessibilityTreeSnapshot tree)
        {
            if (UpdateResult)
            {
                Tree = tree;
            }
            return UpdateResult;
        }

        public bool Announce(AccessibilityAnnouncement announcement)
        {
            LastAnnouncement = announcement;
            return true;
        }

        public void SetTextInputSnapshot(AccessibilityTextInputSnapshot? snapshot)
            => ActiveTextInput = snapshot;

        public bool InvokeAction(AccessibilityActionRequest request)
            => ActionHandler?.Invoke(request) == true;

        public void Detach()
        {
            DetachCount++;
            Tree = null;
            ActionHandler = null;
            TextEditHandler = null;
            ActiveTextInput = null;
        }

        public void Pump() => PumpCount++;
        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                Detach();
            }
        }
    }
}
