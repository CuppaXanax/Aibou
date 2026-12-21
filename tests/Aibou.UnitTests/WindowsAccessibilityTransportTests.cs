using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using System.Diagnostics;
using Aibou.Core.Hosting;
using Aibou.Platform;
using Aibou.Platform.Windows;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
[SupportedOSPlatform("windows10.0")]
public sealed class WindowsAccessibilityTransportTests
{
    [Fact]
    public void WindowsPlatform_RegistersTransport_AndVerifyWindowFallsBackGracefully()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            return;
        }

        using IAibouHost host = CreateVerifyHost().UseWindowsPlatform().Build();
        IPlatformAccessibilityTransport transport = host.Services.GetRequiredService<IPlatformAccessibilityTransport>();
        WindowsPlatformSubsystem subsystem = host.Services.GetRequiredService<WindowsPlatformSubsystem>();
        AccessibilityTreeSnapshot tree = CreateTree(1);

        Assert.Same(subsystem.AccessibilityTransport, transport);
        Assert.False(transport.Attach(tree, _ => true, _ => true));
        Assert.False(transport.UpdateTree(CreateTree(2)));
        Assert.False(transport.Announce(new AccessibilityAnnouncement("Ready", PlatformAccessibilityPoliteness.Polite)));
        Assert.False(transport.BeginTextInput(CreateTextInput(1)));
        Assert.False(transport.UpdateTextInput(CreateTextInput(1)));
        transport.EndTextInput(Guid.Empty);
        transport.Detach();
    }

    [Fact]
    public unsafe void Win32AccessibilityTransport_ExposesFragmentNavigationPatternsActionsAndImeEdits()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            return;
        }

        using var window = new Win32Window(new WindowOptions { Title = "Aibou UIA test" }, new WindowsInputState());
        var transport = new WindowsAccessibilityTransport(window);
        AccessibilityTreeSnapshot tree = CreateTree(1);
        var actions = new List<AccessibilityActionRequest>();
        var edits = new List<AccessibilityTextEditEvent>();
        Assert.True(transport.Attach(tree, request =>
        {
            actions.Add(request);
            return true;
        }, edit =>
        {
            edits.Add(edit);
            return true;
        }));

        try
        {
            Assert.NotEqual(nint.Zero, transport.HandleGetObject(0, WindowsUiaNative.UiaRootObjectId));
            Assert.True(transport.Announce(new AccessibilityAnnouncement(
                "Accessibility ready",
                PlatformAccessibilityPoliteness.Polite)));

            var root = new WindowsUiaNodeProvider(transport, tree.Root!, tree.Version);
            Assert.Equal(0, root.Navigate(3, out IRawElementProviderFragment? firstChild));
            var button = Assert.IsType<WindowsUiaNodeProvider>(firstChild);
            Assert.Equal(0, button.Navigate(1, out IRawElementProviderFragment? secondChild));
            var textBox = Assert.IsType<WindowsUiaNodeProvider>(secondChild);
            Assert.Equal(0, textBox.Navigate(0, out IRawElementProviderFragment? parent));
            Assert.IsType<WindowsUiaNodeProvider>(parent);
            Assert.Equal(0, root.GetFocus(out IRawElementProviderFragment? focused));
            Assert.IsType<WindowsUiaNodeProvider>(focused);

            Assert.Equal(0, button.Invoke());
            Assert.Equal(0, textBox.SetValue("new value"));
            Assert.Equal(0, textBox.SetFocus());
            Assert.Equal(0, textBox.get_Value(out string currentValue));
            Assert.Equal("abc", currentValue);
            Assert.Equal(0, textBox.GetPatternProvider(WindowsUiaNative.ValuePatternId, out nint valueProvider));
            Assert.NotEqual(nint.Zero, valueProvider);
            try
            {
                IValueProvider nativeValueProvider =
                    ComInterfaceMarshaller<IValueProvider>.ConvertToManaged((void*)valueProvider)
                    ?? throw new InvalidOperationException("The generated UI Automation value provider was unavailable.");
                Assert.Equal(0, nativeValueProvider.get_Value(out string nativeValue));
                Assert.Equal("abc", nativeValue);
            }
            finally
            {
                ComInterfaceMarshaller<IValueProvider>.Free((void*)valueProvider);
            }

            Assert.Equal(0, textBox.get_IsReadOnly(out bool isReadOnly));
            Assert.False(isReadOnly);
            Assert.Equal(0, textBox.GetPropertyValue(WindowsUiaNative.NamePropertyId, out UiaVariant nameValue));
            nint nameBstr = (nint)nameValue.Data;
            try
            {
                Assert.Equal("Name", Marshal.PtrToStringBSTR(nameBstr));
            }
            finally
            {
                Marshal.FreeBSTR(nameBstr);
            }
            Assert.Collection(
                actions,
                request => Assert.Equal(PlatformAccessibilityAction.Invoke, request.Action),
                request => Assert.Equal("new value", request.Value),
                request => Assert.Equal(PlatformAccessibilityAction.Focus, request.Action));

            Assert.True(transport.BeginTextInput(CreateTextInput(1)));
            Assert.True(transport.HandleImeComposition("x", committed: false));
            Assert.Equal("x", edits[0].CompositionText);
            Assert.Equal("abc", edits[0].Text);
            Assert.True(transport.HandleImeComposition("字", committed: true));
            Assert.Equal(2, edits.Count);
            Assert.Equal(AccessibilityTextEditKind.Commit, edits[1].Kind);
            Assert.Equal("a字c", edits[1].Text);
            Assert.Equal(2, edits[1].SelectionStart);

            Assert.Equal(0, textBox.GetRuntimeId(out nint runtimeId));
            Assert.NotEqual(nint.Zero, runtimeId);
            Assert.Equal(0, WindowsUiaNative.SafeArrayDestroy(runtimeId));
        }
        finally
        {
            transport.Dispose();
        }
    }

    [Fact]
    public void Win32AccessibilityTransport_RejectsStaleTreesAndReleasesCallbacksOnDetach()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            return;
        }

        using var window = new Win32Window(new WindowOptions { Title = "Aibou UIA failure test" }, new WindowsInputState());
        var transport = new WindowsAccessibilityTransport(window);
        AccessibilityTreeSnapshot initial = CreateTree(1);
        int actionCalls = 0;
        Assert.True(transport.Attach(initial, _ =>
        {
            actionCalls++;
            return true;
        }, _ => true));
        var staleProvider = new WindowsUiaNodeProvider(transport, initial.Root!.Children[0], initial.Version);

        Assert.False(transport.UpdateTree(CreateTree(1)));
        Assert.False(transport.UpdateTree(new AccessibilityTreeSnapshot(2, null)));
        Assert.True(transport.UpdateTree(CreateTree(2)));
        Assert.NotEqual(0, staleProvider.Invoke());
        Assert.Equal(0, actionCalls);
        Assert.False(transport.BeginTextInput(CreateTextInput(1)));
        Assert.False(transport.UpdateTextInput(CreateTextInput(2)));

        transport.Detach();
        Assert.False(transport.IsAttached);
        Assert.Equal(nint.Zero, transport.HandleGetObject(0, WindowsUiaNative.UiaRootObjectId));
        Assert.False(transport.Announce(new AccessibilityAnnouncement("Detached", PlatformAccessibilityPoliteness.Assertive)));
        Assert.False(transport.HandleImeComposition("ignored", committed: true));
        Assert.False(transport.HandleImeCancelled());
        Assert.True(transport.Attach(CreateTree(3), _ => true, _ => true));
        transport.Detach();
        transport.Dispose();
    }

    [Fact]
    public void Win32AccessibilityTransport_DispatchesExternalActionsOnTheWindowThread()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            return;
        }

        using var window = new Win32Window(new WindowOptions { Title = "Aibou UIA dispatch test" }, new WindowsInputState());
        var transport = new WindowsAccessibilityTransport(window);
        AccessibilityTreeSnapshot tree = CreateTree(1);
        int actionThreadId = 0;
        Assert.True(transport.Attach(tree, _ =>
        {
            actionThreadId = Environment.CurrentManagedThreadId;
            return true;
        }, _ => true));
        var root = new WindowsUiaNodeProvider(transport, tree.Root!, tree.Version);
        Assert.Equal(0, root.Navigate(3, out IRawElementProviderFragment? firstChild));
        var button = Assert.IsType<WindowsUiaNodeProvider>(firstChild);
        int windowThreadId = Environment.CurrentManagedThreadId;

        try
        {
            bool invocationSucceeded = false;
            Exception? invocationError = null;
            using var invocationCompleted = new ManualResetEventSlim();
            var worker = new Thread(() =>
            {
                try
                {
                    invocationSucceeded = button.Invoke() == 0;
                }
                catch (Exception exception)
                {
                    invocationError = exception;
                }
                finally
                {
                    invocationCompleted.Set();
                }
            });
            worker.Start();
            var elapsed = Stopwatch.StartNew();
            while (!invocationCompleted.IsSet && elapsed.Elapsed < TimeSpan.FromSeconds(5))
            {
                window.PumpEvents();
                Thread.Sleep(1);
            }

            Assert.True(invocationCompleted.IsSet, "The window thread did not service the accessibility action.");
            worker.Join();
            Assert.Null(invocationError);
            Assert.True(invocationSucceeded);
            Assert.Equal(windowThreadId, actionThreadId);
        }
        finally
        {
            transport.Dispose();
        }
    }

    [Fact]
    public void Win32AccessibilityTransport_UpdateTreeHasNoSteadyStateAllocations()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            return;
        }

        using var window = new Win32Window(new WindowOptions { Title = "Aibou UIA allocation test" }, new WindowsInputState());
        var transport = new WindowsAccessibilityTransport(window);
        AccessibilityTreeSnapshot[] snapshots = Enumerable.Range(1, 502)
            .Select(version => CreateTree((ulong)version))
            .ToArray();
        Assert.True(transport.Attach(snapshots[0], _ => true, _ => true));
        int index = 1;
        try
        {
            AllocationGate.AssertZeroAllocation(
                () => transport.UpdateTree(snapshots[index++]),
                warmupFrames: 100,
                measuredFrames: 300);
        }
        finally
        {
            transport.Dispose();
        }
    }

    private static AibouHostBuilder CreateVerifyHost()
    {
        var builder = AibouHostBuilder.Create();
        builder.AddSingleton(new AibouRunOptions { Mode = AibouRunMode.Verify });
        return builder;
    }

    private static AccessibilityTreeSnapshot CreateTree(ulong version)
    {
        var button = new AccessibilityNodeSnapshot(
            Guid.Parse("96e3af85-6df3-4f4d-8a92-204fc47092a6"),
            "confirm",
            PlatformAccessibilityRole.Button,
            "Confirm",
            string.Empty,
            PlatformAccessibilityState.None,
            PlatformAccessibilityAction.Invoke,
            new AccessibilityRect(0, 0, 120, 40),
            0,
            PlatformAccessibilityPoliteness.Off);
        var textBox = new AccessibilityNodeSnapshot(
            Guid.Parse("9a0a56c4-a4a6-428e-97e4-39a30fd6bd4b"),
            "name",
            PlatformAccessibilityRole.TextBox,
            "Name",
            "abc",
            PlatformAccessibilityState.Focused,
            PlatformAccessibilityAction.Focus | PlatformAccessibilityAction.SetValue,
            new AccessibilityRect(0, 50, 180, 32),
            0,
            PlatformAccessibilityPoliteness.Off);
        var root = new AccessibilityNodeSnapshot(
            Guid.Parse("b2a18372-c73c-466f-b971-5859d762206c"),
            "root",
            PlatformAccessibilityRole.Panel,
            "Main",
            string.Empty,
            PlatformAccessibilityState.None,
            PlatformAccessibilityAction.None,
            new AccessibilityRect(0, 0, 400, 300),
            0,
            PlatformAccessibilityPoliteness.Off,
            [button, textBox]);
        return new AccessibilityTreeSnapshot(version, root);
    }

    private static AccessibilityTextInputSnapshot CreateTextInput(ulong version)
        => new(
            version,
            Guid.Parse("9a0a56c4-a4a6-428e-97e4-39a30fd6bd4b"),
            "abc",
            1,
            0,
            string.Empty,
            1,
            0,
            new AccessibilityRect(0, 50, 1, 20));
}
