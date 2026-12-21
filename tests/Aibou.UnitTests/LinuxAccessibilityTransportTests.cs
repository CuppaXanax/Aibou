using Aibou.Platform;
using Aibou.Platform.Linux;
using Aibou.Core.Hosting;
using Xunit;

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
