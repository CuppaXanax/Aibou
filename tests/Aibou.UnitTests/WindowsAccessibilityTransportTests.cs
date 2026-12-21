using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using System.Diagnostics;
using System.Runtime.CompilerServices;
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

            WindowsUiaRootProvider root = transport.RootProvider!;
            Assert.Equal(0, root.Navigate(3, out IRawElementProviderFragment? firstChild));
            var button = Assert.IsType<WindowsUiaNodeProvider>(firstChild);
            Assert.Equal(0, button.Navigate(1, out IRawElementProviderFragment? secondChild));
            var textBox = Assert.IsType<WindowsUiaNodeProvider>(secondChild);
            Assert.Equal(0, textBox.Navigate(0, out IRawElementProviderFragment? parent));
            Assert.IsType<WindowsUiaRootProvider>(parent);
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
    public unsafe void Win32AccessibilityTransport_UsesNativeUiaInterfaceVtablesAndVariantSize()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            return;
        }

        using var window = new Win32Window(new WindowOptions { Title = "Aibou UIA ABI test" }, new WindowsInputState());
        var transport = new WindowsAccessibilityTransport(window);
        int nativeInvokeCalls = 0;
        Assert.True(transport.Attach(CreateTree(1), request =>
        {
            if (request.Action == PlatformAccessibilityAction.Invoke)
            {
                nativeInvokeCalls++;
            }

            return true;
        }, _ => true));
        WindowsUiaRootProvider root = transport.RootProvider!;
        nint simple = (nint)ComInterfaceMarshaller<IRawElementProviderSimple>.ConvertToUnmanaged(root);
        nint fragment = nint.Zero;
        nint fragmentRoot = nint.Zero;
        nint childFragment = nint.Zero;
        nint childSimple = nint.Zero;
        nint valueProvider = nint.Zero;
        nint rootFromChild = nint.Zero;
        try
        {
            Guid simpleIid = new("d6dd68d1-86fd-4332-8666-9abedea2d24c");
            Guid fragmentIid = new("f7063da8-8359-439c-9297-bbc5299a7d87");
            Guid fragmentRootIid = new("620ce2a5-ab8f-40a9-86cb-de3c75599b58");
            Guid invokeIid = new("54fcb24b-e18e-47a2-b4d3-eccbe77599a2");
            Guid valueIid = new("c7935180-6fb3-4201-b174-7df73adbf64a");

            Assert.Equal(0, QueryInterface(simple, simpleIid, out nint queriedSimple));
            Release(queriedSimple);
            Assert.Equal(0, QueryInterface(simple, fragmentIid, out fragment));
            Assert.Equal(0, QueryInterface(simple, fragmentRootIid, out fragmentRoot));

            nint* simpleVtable = *(nint**)simple;
            delegate* unmanaged[Stdcall]<nint, int*, int> getOptions =
                (delegate* unmanaged[Stdcall]<nint, int*, int>)simpleVtable[3];
            int options = 0;
            Assert.Equal(0, getOptions(simple, &options));
            Assert.NotEqual(0, options);

            byte* variant = stackalloc byte[32];
            new Span<byte>(variant, 32).Fill(0xCC);
            delegate* unmanaged[Stdcall]<nint, int, nint, int> getProperty =
                (delegate* unmanaged[Stdcall]<nint, int, nint, int>)simpleVtable[5];
            Assert.Equal(0, getProperty(simple, WindowsUiaNative.NamePropertyId, (nint)variant));
            Assert.Equal((ushort)8, Unsafe.ReadUnaligned<ushort>(variant));
            nint nameBstr = Unsafe.ReadUnaligned<nint>(variant + 8);
            try
            {
                Assert.Equal("Main", Marshal.PtrToStringBSTR(nameBstr));
            }
            finally
            {
                Marshal.FreeBSTR(nameBstr);
            }

            int variantSize = IntPtr.Size == 8 ? 24 : 16;
            for (int i = variantSize; i < 32; i++)
            {
                Assert.Equal((byte)0xCC, variant[i]);
            }

            nint* fragmentVtable = *(nint**)fragment;
            delegate* unmanaged[Stdcall]<nint, int, nint*, int> navigate =
                (delegate* unmanaged[Stdcall]<nint, int, nint*, int>)fragmentVtable[3];
            Assert.Equal(0, navigate(fragment, 3, &childFragment));
            Assert.NotEqual(nint.Zero, childFragment);
            nint buttonFragment = childFragment;
            Assert.Equal(0, QueryInterface(buttonFragment, invokeIid, out nint invokeProvider));
            nint* invokeVtable = *(nint**)invokeProvider;
            delegate* unmanaged[Stdcall]<nint, int> invoke =
                (delegate* unmanaged[Stdcall]<nint, int>)invokeVtable[3];
            Assert.Equal(0, invoke(invokeProvider));
            Assert.Equal(1, nativeInvokeCalls);
            Release(invokeProvider);

            childFragment = nint.Zero;
            nint* buttonVtable = *(nint**)buttonFragment;
            delegate* unmanaged[Stdcall]<nint, int, nint*, int> navigateSibling =
                (delegate* unmanaged[Stdcall]<nint, int, nint*, int>)buttonVtable[3];
            Assert.Equal(0, navigateSibling(buttonFragment, 1, &childFragment));
            Release(buttonFragment);
            Assert.NotEqual(nint.Zero, childFragment);

            Assert.Equal(unchecked((int)0x80004002), QueryInterface(childFragment, fragmentRootIid, out nint unsupported));
            Assert.Equal(nint.Zero, unsupported);
            Assert.Equal(0, QueryInterface(childFragment, simpleIid, out childSimple));
            Assert.Equal(0, QueryInterface(childFragment, valueIid, out valueProvider));
            nint* childSimpleVtable = *(nint**)childSimple;
            delegate* unmanaged[Stdcall]<nint, int, nint*, int> getPattern =
                (delegate* unmanaged[Stdcall]<nint, int, nint*, int>)childSimpleVtable[4];
            nint patternProvider = nint.Zero;
            Assert.Equal(0, getPattern(childSimple, WindowsUiaNative.ValuePatternId, &patternProvider));
            Assert.NotEqual(nint.Zero, patternProvider);
            Release(patternProvider);

            nint* childFragmentVtable = *(nint**)childFragment;
            delegate* unmanaged[Stdcall]<nint, nint*, int> getFragmentRoot =
                (delegate* unmanaged[Stdcall]<nint, nint*, int>)childFragmentVtable[8];
            Assert.Equal(0, getFragmentRoot(childFragment, &rootFromChild));
            Assert.NotEqual(nint.Zero, rootFromChild);
            Assert.Equal(0, QueryInterface(rootFromChild, fragmentRootIid, out nint queriedRoot));
            Release(queriedRoot);

            nint* valueVtable = *(nint**)valueProvider;
            delegate* unmanaged[Stdcall]<nint, nint, int> setValue =
                (delegate* unmanaged[Stdcall]<nint, nint, int>)valueVtable[3];
            nint inputBstr = Marshal.StringToBSTR("changed");
            try
            {
                Assert.Equal(0, setValue(valueProvider, inputBstr));
            }
            finally
            {
                Marshal.FreeBSTR(inputBstr);
            }

            delegate* unmanaged[Stdcall]<nint, nint*, int> getValue =
                (delegate* unmanaged[Stdcall]<nint, nint*, int>)valueVtable[4];
            nint valueBstr = nint.Zero;
            Assert.Equal(0, getValue(valueProvider, &valueBstr));
            try
            {
                Assert.Equal("abc", Marshal.PtrToStringBSTR(valueBstr));
            }
            finally
            {
                Marshal.FreeBSTR(valueBstr);
            }

            Assert.True(transport.UpdateTree(CreateTree(2)));
            valueBstr = nint.Zero;
            Assert.Equal(0, getValue(valueProvider, &valueBstr));
            Assert.Equal("abc", Marshal.PtrToStringBSTR(valueBstr));
            Marshal.FreeBSTR(valueBstr);

            nint* rootVtable = *(nint**)fragmentRoot;
            delegate* unmanaged[Stdcall]<nint, double, double, nint*, int> providerFromPoint =
                (delegate* unmanaged[Stdcall]<nint, double, double, nint*, int>)rootVtable[3];
            WindowsUiaNative.NativePoint screenOrigin = default;
            Assert.True(WindowsUiaNative.ClientToScreen(transport.NativeHandle, ref screenOrigin));
            nint hitProvider = nint.Zero;
            Assert.Equal(0, providerFromPoint(
                fragmentRoot,
                screenOrigin.X + 10 * transport.DpiScale,
                screenOrigin.Y + 10 * transport.DpiScale,
                &hitProvider));
            Assert.NotEqual(nint.Zero, hitProvider);
            Release(hitProvider);

            delegate* unmanaged[Stdcall]<nint, nint*, int> getFocus =
                (delegate* unmanaged[Stdcall]<nint, nint*, int>)rootVtable[4];
            nint focused = nint.Zero;
            Assert.Equal(0, getFocus(fragmentRoot, &focused));
            Assert.NotEqual(nint.Zero, focused);
            Release(focused);

            Assert.True(transport.UpdateTree(CreateTreeWithoutChildren(3)));
            valueBstr = nint.Zero;
            Assert.Equal(WindowsUiaNative.ErrorNotAvailable, getValue(valueProvider, &valueBstr));
            if (valueBstr != nint.Zero)
            {
                Marshal.FreeBSTR(valueBstr);
            }
        }
        finally
        {
            Release(rootFromChild);
            Release(valueProvider);
            Release(childSimple);
            Release(childFragment);
            Release(fragmentRoot);
            Release(fragment);
            ComInterfaceMarshaller<IRawElementProviderSimple>.Free((void*)simple);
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
        WindowsUiaRootProvider rootProvider = transport.RootProvider!;
        var staleProvider = new WindowsUiaNodeProvider(
            transport,
            initial.Root!.Children[0].StableId,
            rootProvider.AttachmentGeneration);

        Assert.False(transport.UpdateTree(CreateTree(1)));
        Assert.False(transport.UpdateTree(new AccessibilityTreeSnapshot(2, null)));
        Assert.True(transport.UpdateTree(CreateTree(2)));
        Assert.Same(rootProvider, transport.RootProvider);
        Assert.Equal(0, staleProvider.Invoke());
        Assert.Equal(1, actionCalls);
        Assert.True(transport.UpdateTree(CreateTreeWithoutButton(3)));
        Assert.Equal(WindowsUiaNative.ErrorNotAvailable, staleProvider.Invoke());
        Assert.Equal(1, actionCalls);
        Assert.True(transport.UpdateTree(CreateTreeWithNewRoot(4)));
        Assert.False(rootProvider.IsAvailable);
        WindowsUiaRootProvider replacementRoot = transport.RootProvider!;
        Assert.NotSame(rootProvider, replacementRoot);
        Assert.True(replacementRoot.IsAvailable);
        Assert.False(transport.BeginTextInput(CreateTextInput(1)));
        Assert.False(transport.UpdateTextInput(CreateTextInput(2)));

        WindowsUiaRootProvider rootBeforeDetach = replacementRoot;
        transport.Detach();
        Assert.False(transport.IsAttached);
        Assert.Equal(nint.Zero, transport.HandleGetObject(0, WindowsUiaNative.UiaRootObjectId));
        Assert.False(transport.Announce(new AccessibilityAnnouncement("Detached", PlatformAccessibilityPoliteness.Assertive)));
        Assert.False(transport.HandleImeComposition("ignored", committed: true));
        Assert.False(transport.HandleImeCancelled());
        Assert.True(transport.Attach(CreateTree(3), _ => true, _ => true));
        Assert.False(rootBeforeDetach.IsAvailable);
        Assert.NotSame(rootBeforeDetach, transport.RootProvider);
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
        WindowsUiaRootProvider root = transport.RootProvider!;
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

    private static unsafe int QueryInterface(nint unknown, Guid iid, out nint result)
    {
        Guid interfaceId = iid;
        nint* vtable = *(nint**)unknown;
        delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int> query =
            (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)vtable[0];
        nint queried = nint.Zero;
        int hresult = query(unknown, &interfaceId, &queried);
        result = queried;
        return hresult;
    }

    private static unsafe void Release(nint unknown)
    {
        if (unknown == nint.Zero)
        {
            return;
        }

        nint* vtable = *(nint**)unknown;
        delegate* unmanaged[Stdcall]<nint, uint> release =
            (delegate* unmanaged[Stdcall]<nint, uint>)vtable[2];
        _ = release(unknown);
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

    private static AccessibilityTreeSnapshot CreateTreeWithoutButton(ulong version)
    {
        AccessibilityNodeSnapshot root = CreateTree(version).Root!;
        var reducedRoot = new AccessibilityNodeSnapshot(
            root.StableId,
            root.Id,
            root.Role,
            root.Label,
            root.Value,
            root.States,
            root.Actions,
            root.Bounds,
            root.HeadingLevel,
            root.Politeness,
            [root.Children[1]],
            root.FlowDirection);
        return new AccessibilityTreeSnapshot(version, reducedRoot);
    }

    private static AccessibilityTreeSnapshot CreateTreeWithNewRoot(ulong version)
    {
        AccessibilityNodeSnapshot root = CreateTreeWithoutButton(version).Root!;
        var changedRoot = new AccessibilityNodeSnapshot(
            Guid.Parse("73b83a6f-445d-43e9-83c9-090e0bc8497d"),
            root.Id,
            root.Role,
            root.Label,
            root.Value,
            root.States,
            root.Actions,
            root.Bounds,
            root.HeadingLevel,
            root.Politeness,
            root.Children,
            root.FlowDirection);
        return new AccessibilityTreeSnapshot(version, changedRoot);
    }

    private static AccessibilityTreeSnapshot CreateTreeWithoutChildren(ulong version)
    {
        AccessibilityNodeSnapshot root = CreateTree(version).Root!;
        var emptyRoot = new AccessibilityNodeSnapshot(
            root.StableId,
            root.Id,
            root.Role,
            root.Label,
            root.Value,
            root.States,
            root.Actions,
            root.Bounds,
            root.HeadingLevel,
            root.Politeness);
        return new AccessibilityTreeSnapshot(version, emptyRoot);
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
