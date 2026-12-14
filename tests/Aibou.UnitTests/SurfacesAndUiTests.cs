using System.Numerics;
using Aibou.Input;
using Aibou.Platform;
using Aibou.Rendering;
using Aibou.Rhi;
using Aibou.Rhi.WebGpu;
using Aibou.Surfaces;
using Aibou.UI;
using R3;
using Xunit;

namespace Aibou.UnitTests;

/// <summary>
/// Unit tests covering <see cref="SurfaceCompositor"/>, <see cref="PixelSurface"/>, <see cref="UiLayoutEngine"/>,
/// <see cref="UiFocusManager"/>, <see cref="UiSurfaceHost"/>, and Cysharp R3 reactive UI bindings.
/// </summary>
public sealed class SurfacesAndUiTests
{
    [Fact]
    public void PixelSurface_TracksDirtyRectUnion_AndVersionMonotonically()
    {
        var surface = new PixelSurface(new SurfaceId(1), "hud", 128, 64);
        Assert.Equal(0UL, surface.Version);
        Assert.False(surface.IsDirty);

        surface.FillRect(10, 12, 20, 10, 0xFF0000FF);
        Assert.True(surface.IsDirty);
        Assert.Equal(1UL, surface.Version);

        surface.FillRect(40, 20, 10, 15, 0x00FF00FF);
        Assert.Equal(2UL, surface.Version);

        SurfaceDirtyRect dirty = surface.ConsumeDirtyRect();
        Assert.Equal(new SurfaceDirtyRect(10, 12, 40, 23), dirty);
        Assert.False(surface.IsDirty);
        Assert.Equal(SurfaceDirtyRect.Empty, surface.ConsumeDirtyRect());

        ReadOnlySpan<byte> pixels = surface.ReadRgba8Pixels();
        int redOffset = ((12 * 128) + 10) * 4;
        Assert.Equal(255, pixels[redOffset]);
        Assert.Equal(0, pixels[redOffset + 1]);
        Assert.Equal(0, pixels[redOffset + 2]);
        Assert.Equal(255, pixels[redOffset + 3]);

        surface.Resize(64, 32);
        Assert.Equal(64, surface.Width);
        Assert.Equal(32, surface.Height);
        Assert.True(surface.IsDirty);
        Assert.Equal(new SurfaceDirtyRect(0, 0, 64, 32), surface.ConsumeDirtyRect());
    }

    [Fact]
    public void SurfaceCompositor_NotifiesSurfacesOnFocusGainAndLoss()
    {
        var a = new PixelSurface(new SurfaceId(10), "panelA", 100, 100);
        var b = new PixelSurface(new SurfaceId(11), "panelB", 100, 100);
        var eventsA = new List<bool>();
        var eventsB = new List<bool>();
        a.FocusChangedHandler = eventsA.Add;
        b.FocusChangedHandler = eventsB.Add;

        var compositor = new SurfaceCompositor();
        compositor.AddLayer(SurfaceLayer.CreateScreen2D(a, new Vector2(0, 0), new Vector2(100, 100), zOrder: 0));
        compositor.AddLayer(SurfaceLayer.CreateScreen2D(b, new Vector2(200, 0), new Vector2(100, 100), zOrder: 0));

        // Click panel A -> A gains focus.
        Assert.True(compositor.DispatchPointer2D(new Vector2(50, 50), SurfacePointerEventKind.Down));
        Assert.True(a.HasFocus);
        Assert.False(b.HasFocus);
        Assert.Equal([true], eventsA);

        // Clicking A again does not fire duplicate focus events.
        Assert.True(compositor.DispatchPointer2D(new Vector2(55, 55), SurfacePointerEventKind.Down));
        Assert.Single(eventsA);

        // Click panel B -> A loses focus, B gains focus.
        Assert.True(compositor.DispatchPointer2D(new Vector2(250, 50), SurfacePointerEventKind.Down));
        Assert.False(a.HasFocus);
        Assert.True(b.HasFocus);
        Assert.Equal([true, false], eventsA);
        Assert.Equal([true], eventsB);

        // Removing focused layer B clears focus and notifies B(false).
        Assert.True(compositor.RemoveLayer(b.Id));
        Assert.False(b.HasFocus);
        Assert.Null(compositor.FocusedSurface);
        Assert.Equal([true, false], eventsB);
    }

    [Fact]
    public void SurfaceCompositor_RoutesPointerCapture_EnterLeave_Keyboard_AndTextInput()
    {
        var a = new PixelSurface(new SurfaceId(31), "panelA", 100, 100);
        var b = new PixelSurface(new SurfaceId(32), "panelB", 100, 100);
        var pointerA = new List<SurfacePointerEvent>();
        var pointerB = new List<SurfacePointerEvent>();
        var keysA = new List<SurfaceKeyEvent>();
        var textA = new List<string>();
        a.PointerEventHandler = pointerA.Add;
        b.PointerEventHandler = pointerB.Add;
        a.KeyEventHandler = keysA.Add;
        a.TextInputHandler = e => textA.Add(e.Text);

        var compositor = new SurfaceCompositor();
        compositor.AddLayer(SurfaceLayer.CreateScreen2D(a, new Vector2(0, 0), new Vector2(100, 100), zOrder: 0));
        compositor.AddLayer(SurfaceLayer.CreateScreen2D(b, new Vector2(200, 0), new Vector2(100, 100), zOrder: 0));

        // Hover A -> Enter A
        Assert.True(compositor.DispatchPointer2D(new Vector2(20, 20), SurfacePointerEventKind.Move));
        Assert.Same(a, compositor.HoveredSurface);
        Assert.Contains(pointerA, e => e.Kind == SurfacePointerEventKind.Enter);

        // Press on A -> captures pointer to A; drag outside onto B -> Move & Up still go to A!
        Assert.True(compositor.DispatchPointer2D(new Vector2(20, 20), SurfacePointerEventKind.Down));
        Assert.Same(a, compositor.CapturedSurface);
        Assert.True(compositor.DispatchPointer2D(new Vector2(250, 50), SurfacePointerEventKind.Move));
        Assert.Empty(pointerB);
        Assert.True(compositor.DispatchPointer2D(new Vector2(250, 50), SurfacePointerEventKind.Up));
        Assert.Null(compositor.CapturedSurface);
        Assert.Same(b, compositor.HoveredSurface);
        Assert.Contains(pointerA, e => e.Kind == SurfacePointerEventKind.Up && e.LocalX > 200f);
        Assert.Contains(pointerA, e => e.Kind == SurfacePointerEventKind.Leave);
        Assert.Contains(pointerB, e => e.Kind == SurfacePointerEventKind.Enter);

        // Keyboard + text input route to FocusedSurface (still A)
        Assert.True(compositor.DispatchKey(new SurfaceKeyEvent(KeyCode.A, IsDown: true, SurfaceKeyModifiers.Shift)));
        Assert.True(compositor.DispatchTextInput(new SurfaceTextInputEvent("Hello")));
        Assert.Single(keysA);
        Assert.Equal(KeyCode.A, keysA[0].Key);
        Assert.Equal(["Hello"], textA);
    }

    [Fact]
    public void PixelSurface_SupportsExplicitPremultipliedAndStraightAlphaModes()
    {
        var premul = new PixelSurface(new SurfaceId(41), "premul", 2, 2, SurfaceAlphaMode.Premultiplied);
        premul.Clear(0xFF804080);
        ReadOnlySpan<byte> p = premul.ReadRgba8Pixels();
        Assert.Equal(128, p[0]); // 255 * 128 / 255
        Assert.Equal(64, p[1]);  // 128 * 128 / 255
        Assert.Equal(32, p[2]);  // 64 * 128 / 255
        Assert.Equal(128, p[3]);

        var straight = new PixelSurface(new SurfaceId(42), "straight", 2, 2, SurfaceAlphaMode.Straight);
        straight.Clear(0xFF804080);
        ReadOnlySpan<byte> s = straight.ReadRgba8Pixels();
        Assert.Equal(255, s[0]);
        Assert.Equal(128, s[1]);
        Assert.Equal(64, s[2]);
        Assert.Equal(128, s[3]);
    }

    [Fact]
    public void SurfaceCompositor_HitTests2DByZOrder_AndTracksFocus()
    {
        var backSurface = new PixelSurface(new SurfaceId(1), "back", 200, 100);
        var frontSurface = new PixelSurface(new SurfaceId(2), "front", 100, 50);

        SurfacePointerEvent? frontReceived = null;
        frontSurface.PointerEventHandler = e => frontReceived = e;

        var compositor = new SurfaceCompositor();
        var backLayer = SurfaceLayer.CreateScreen2D(backSurface, new Vector2(0, 0), new Vector2(200, 100), zOrder: 1);
        var frontLayer = SurfaceLayer.CreateScreen2D(frontSurface, new Vector2(50, 25), new Vector2(100, 50), zOrder: 10);
        compositor.AddLayer(frontLayer);
        compositor.AddLayer(backLayer);

        // Visible layers are sorted back-to-front by ZOrder.
        ReadOnlySpan<SurfaceLayer> visible = compositor.GetVisibleLayers();
        Assert.Equal(2, visible.Length);
        Assert.Same(backLayer, visible[0]);
        Assert.Same(frontLayer, visible[1]);

        // Overlap point hits front layer first.
        Assert.True(compositor.TryHitTest2D(new Vector2(75, 50), out SurfaceHitResult hit));
        Assert.Same(frontLayer, hit.Layer);
        Assert.Equal(25f, hit.LocalX, 2);
        Assert.Equal(25f, hit.LocalY, 2);

        // Non-overlapping point hits back layer.
        Assert.True(compositor.TryHitTest2D(new Vector2(10, 10), out SurfaceHitResult backHit));
        Assert.Same(backLayer, backHit.Layer);

        // Pointer dispatch updates FocusedSurface and delivers local coordinates.
        Assert.True(compositor.DispatchPointer2D(new Vector2(75, 50), SurfacePointerEventKind.Down, MouseButton.Left));
        Assert.Same(frontSurface, compositor.FocusedSurface);
        Assert.NotNull(frontReceived);
        Assert.Equal(SurfacePointerEventKind.Down, frontReceived!.Value.Kind);
        Assert.Equal(25f, frontReceived.Value.LocalX, 2);
        Assert.Equal(25f, frontReceived.Value.LocalY, 2);

        // Making front non-interactive falls through to back.
        frontLayer.Interactive = false;
        Assert.True(compositor.TryHitTest2D(new Vector2(75, 50), out SurfaceHitResult fallthrough));
        Assert.Same(backLayer, fallthrough.Layer);
    }

    [Fact]
    public void SurfaceCompositor_HitTests3DSpatialPanel_WithExactUvPixelMapping()
    {
        var nearSurface = new PixelSurface(new SurfaceId(10), "xr-panel-near", 400, 200);
        var farSurface = new PixelSurface(new SurfaceId(11), "xr-panel-far", 400, 200);

        SurfacePointerEvent? received = null;
        nearSurface.PointerEventHandler = e => received = e;

        var compositor = new SurfaceCompositor();
        var nearLayer = SurfaceLayer.CreateWorld3D(
            nearSurface,
            new SurfaceTransform3D(
                Position: new Vector3(0f, 0f, -2f),
                Rotation: Quaternion.Identity,
                PhysicalSizeMeters: new Vector2(2f, 1f)));
        var farLayer = SurfaceLayer.CreateWorld3D(
            farSurface,
            new SurfaceTransform3D(
                Position: new Vector3(0f, 0f, -4f),
                Rotation: Quaternion.Identity,
                PhysicalSizeMeters: new Vector2(2f, 1f)));

        compositor.AddLayer(farLayer);
        compositor.AddLayer(nearLayer);

        // Center ray hits near panel at exact center (200, 100) at distance 2m.
        Assert.True(compositor.TryHitTest3D(Vector3.Zero, new Vector3(0f, 0f, -1f), out SurfaceHitResult centerHit));
        Assert.Same(nearLayer, centerHit.Layer);
        Assert.Equal(2f, centerHit.Distance, 3);
        Assert.Equal(200f, centerHit.LocalX, 2);
        Assert.Equal(100f, centerHit.LocalY, 2);

        // Top-left quadrant ray: x = -0.5m (u = 0.25 -> 100px), y = +0.25m (v = 0.25 -> 50px).
        Vector3 topLeftDir = Vector3.Normalize(new Vector3(-0.5f, 0.25f, -2f));
        Assert.True(compositor.DispatchPointer3D(Vector3.Zero, topLeftDir, SurfacePointerEventKind.Down));
        Assert.Same(nearSurface, compositor.FocusedSurface);
        Assert.NotNull(received);
        Assert.Equal(100f, received!.Value.LocalX, 2);
        Assert.Equal(50f, received.Value.LocalY, 2);

        // Ray outside quad bounds misses.
        Assert.False(compositor.TryHitTest3D(Vector3.Zero, new Vector3(2f, 0f, -1f), out _));
    }

    [Fact]
    public void SurfaceCompositor_SteadyStateQueries_AllocateZeroBytes()
    {
        var compositor = new SurfaceCompositor();
        var s2d = new PixelSurface(new SurfaceId(1), "s2d", 200, 100);
        var s3d = new PixelSurface(new SurfaceId(2), "s3d", 200, 100);
        compositor.AddLayer(SurfaceLayer.CreateScreen2D(s2d, Vector2.Zero, new Vector2(200, 100), zOrder: 1));
        compositor.AddLayer(SurfaceLayer.CreateWorld3D(s3d, new SurfaceTransform3D(new Vector3(0, 0, -2), Quaternion.Identity, new Vector2(2, 1)), zOrder: 2));

        AllocationGate.AssertZeroAllocation(() =>
        {
            ReadOnlySpan<SurfaceLayer> layers = compositor.GetVisibleLayers();
            _ = layers.Length;
            _ = compositor.TryHitTest2D(new Vector2(50, 50), out _);
            _ = compositor.TryHitTest3D(Vector3.Zero, new Vector3(0, 0, -1), out _);
        });
    }

    [Fact]
    public void UiLayoutEngine_ComputesFlexRowAndColumnGeometry_AndAllocatesZeroBytesWhenClean()
    {
        var root = new UiPanel
        {
            FlexDirection = UiFlexDirection.Column,
            Padding = new UiThickness(10),
            Gap = 8
        };

        var header = new UiPanel { Height = 30 };
        var row = new UiPanel
        {
            FlexDirection = UiFlexDirection.Row,
            Height = 40,
            Gap = 6
        };
        var leftBtn = new UiButton("A") { Width = 60 };
        var rightBtn = new UiButton("B") { Width = 80 };
        row.AddChild(leftBtn);
        row.AddChild(rightBtn);
        root.AddChild(header);
        root.AddChild(row);

        var engine = new UiLayoutEngine();
        Assert.True(engine.Layout(root, 300, 200));

        Assert.Equal(new UiRect(0, 0, 300, 200), root.LayoutRect);
        Assert.Equal(new UiRect(10, 10, 280, 30), header.LayoutRect);
        Assert.Equal(new UiRect(10, 48, 280, 40), row.LayoutRect);
        Assert.Equal(new UiRect(10, 48, 60, 40), leftBtn.LayoutRect);
        Assert.Equal(new UiRect(76, 48, 80, 40), rightBtn.LayoutRect);

        // Clean layout returns false and allocates 0 bytes.
        Assert.False(engine.Layout(root, 300, 200));
        AllocationGate.AssertZeroAllocation(() =>
        {
            _ = engine.Layout(root, 300, 200);
        });

        leftBtn.Dispose();
        rightBtn.Dispose();
    }

    [Fact]
    public void UiSurfaceHost_R3ReactiveBindings_PointerClick_FocusNavigation_AndPixelRendering()
    {
        using var counter = new ReactiveProperty<int>(0);

        var root = new UiPanel
        {
            BackgroundColor = new UiColor(20, 24, 34, 255),
            Padding = new UiThickness(8),
            Gap = 8,
            FlexDirection = UiFlexDirection.Column
        };

        var label = new UiText
        {
            Height = 20,
            TextColor = UiColor.White,
            FontScale = 1
        };
        using IDisposable textSub = label.BindText(counter.Select(v => $"COUNT: {v}"));

        using var incButton = new UiButton("INC")
        {
            Width = 100,
            Height = 32,
            BackgroundColor = new UiColor(40, 120, 220, 255),
            HoverColor = new UiColor(60, 140, 240, 255),
            PressedColor = new UiColor(220, 80, 40, 255),
            FocusedColor = new UiColor(80, 180, 100, 255)
        };
        using var resetButton = new UiButton("RESET")
        {
            Width = 100,
            Height = 32
        };

        int incClicks = 0;
        using IDisposable incSub = incButton.Clicked.Subscribe(_ =>
        {
            incClicks++;
            counter.Value++;
        });
        using IDisposable resetSub = resetButton.Clicked.Subscribe(_ => counter.Value = 0);

        root.AddChild(label);
        root.AddChild(incButton);
        root.AddChild(resetButton);

        using var host = new UiSurfaceHost(new SurfaceId(42), "hud-ui", 200, 120, root);
        Assert.Equal("COUNT: 0", label.Text);

        Assert.True(host.UpdateAndRender());
        byte[] frame1Pixels = host.Surface.ReadRgba8Pixels().ToArray();
        ulong version1 = host.Surface.Version;
        Assert.True(version1 > 0);

        // Verify button background pixel was actually painted.
        int bx = (int)(incButton.LayoutRect.X + 4);
        int by = (int)(incButton.LayoutRect.Y + 4);
        int btnOffset = ((by * host.Surface.Width) + bx) * 4;
        Assert.Equal(40, frame1Pixels[btnOffset]);
        Assert.Equal(120, frame1Pixels[btnOffset + 1]);
        Assert.Equal(220, frame1Pixels[btnOffset + 2]);
        Assert.Equal(255, frame1Pixels[btnOffset + 3]);

        // Clean frame does not re-render.
        Assert.False(host.UpdateAndRender());

        // Pointer click on incButton triggers R3 Clicked -> updates ReactiveProperty -> updates UiText.
        float clickX = incButton.LayoutRect.X + 10f;
        float clickY = incButton.LayoutRect.Y + 10f;
        var downEv = new SurfacePointerEvent(SurfacePointerEventKind.Down, clickX, clickY, MouseButton.Left);
        var upEv = new SurfacePointerEvent(SurfacePointerEventKind.Up, clickX, clickY, MouseButton.Left);
        host.Surface.HandlePointerEvent(in downEv);
        host.Surface.HandlePointerEvent(in upEv);

        Assert.Equal(1, incClicks);
        Assert.Equal(1, counter.Value);
        Assert.Equal("COUNT: 1", label.Text);
        Assert.True(host.UpdateAndRender());
        Assert.True(host.Surface.Version > version1);

        // Keyboard/Gamepad UiFocusManager navigation + Aibou.Input Confirm action + accessible FocusChanged stream.
        var focusedHistory = new List<UiElement?>();
        using IDisposable focusSub = host.FocusManager.FocusChanged.Subscribe(el => focusedHistory.Add(el));

        var inputManager = new InputManager();
        InputActionMap uiMap = inputManager.CreateActionMap("UI");
        InputActionId nextAction = uiMap.AddButton("Next", InputBinding.FromKey(KeyCode.Tab));
        InputActionId confirmAction = uiMap.AddButton("Confirm", InputBinding.FromKey(KeyCode.Enter), InputBinding.FromGamepadButton(GamepadButtons.A));
        inputManager.PushContext("UI");

        var sim = new SimulatedInputState();
        // Currently incButton is focused from the click; pressing Next moves focus to resetButton.
        sim.PressKey(KeyCode.Tab);
        inputManager.Update(sim, 0.016f);
        host.FocusManager.ProcessActions(root, inputManager, confirmAction: confirmAction, nextAction: nextAction);
        Assert.Same(resetButton, host.FocusManager.FocusedElement);
        Assert.True(resetButton.IsFocused);
        Assert.Contains(resetButton, focusedHistory);

        // Confirm via gamepad A button activates resetButton -> resets counter back to 0!
        sim.NextFrame();
        sim.ReleaseKey(KeyCode.Tab);
        sim.SetGamepad(0, new GamepadState(true, Vector2.Zero, Vector2.Zero, 0f, 0f, GamepadButtons.A));
        inputManager.Update(sim, 0.016f);
        host.FocusManager.ProcessActions(root, inputManager, confirmAction: confirmAction, nextAction: nextAction);

        Assert.Equal(0, counter.Value);
        Assert.Equal("COUNT: 0", label.Text);
        Assert.True(host.UpdateAndRender());
    }

    [Fact]
    public void SurfaceGpuUploader_DirtyRectPartialUpload_Resize_CleanSkip_AndZeroAlloc()
    {
        var bridge = new RecordingRegionWebGpuBridge();
        using var device = new WebGpuRhiDevice(new WebGpuRhiOptions { Bridge = bridge });
        using var uploader = new SurfaceGpuUploader(device);

        var surface = new PixelSurface(new SurfaceId(77), "hud-dirty-test", 128, 64);
        surface.Clear(0x102030FF);

        // Initial sync allocates texture and uploads full 128x64 surface.
        RhiTextureHandle tex1 = uploader.Sync(surface);
        Assert.True(tex1.IsValid);
        Assert.True(uploader.TryGetTexture(surface.Id, out RhiTextureHandle cached));
        Assert.Equal(tex1, cached);
        Assert.Equal(1L, uploader.TotalRegionUploads);
        Assert.Equal(128L * 64 * 4, uploader.TotalUploadedBytes);
        Assert.Equal(1, bridge.RegionUploads.Count);
        Assert.Equal((0u, 0u, 128u, 64u, 128u * 4u), bridge.RegionUploads[0]);

        // Clean surface triggers 0 uploads.
        RhiTextureHandle texClean = uploader.Sync(surface);
        Assert.Equal(tex1, texClean);
        Assert.Equal(1L, uploader.TotalRegionUploads);
        Assert.Equal(1, bridge.RegionUploads.Count);

        // Partial dirty rect uploads ONLY (16, 24, 32, 12) with exact source stride (128 * 4).
        surface.FillRect(16, 24, 32, 12, 0xFF8844CC);
        RhiTextureHandle texDirty = uploader.Sync(surface);
        Assert.Equal(tex1, texDirty);
        Assert.Equal(2L, uploader.TotalRegionUploads);
        Assert.Equal((128L * 64 * 4) + (32L * 12 * 4), uploader.TotalUploadedBytes);
        Assert.Equal(2, bridge.RegionUploads.Count);
        Assert.Equal((16u, 24u, 32u, 12u, 128u * 4u), bridge.RegionUploads[1]);
        // PixelSurface defaults to premultiplied alpha: 0xFF8844CC -> (0xCC, 0x6D, 0x36, 0xCC)
        Assert.Equal(SurfaceAlphaMode.Premultiplied, surface.AlphaMode);
        Assert.Equal((byte)0xCC, bridge.LastFirstPixelR);
        Assert.Equal((byte)0x6D, bridge.LastFirstPixelG);
        Assert.Equal((byte)0x36, bridge.LastFirstPixelB);
        Assert.Equal((byte)0xCC, bridge.LastFirstPixelA);

        // Steady-state clean Sync must allocate 0 B.
        AllocationGate.AssertZeroAllocation(() => _ = uploader.Sync(surface));

        // Steady-state dirty Sync must also allocate 0 B when bridge does not allocate.
        bridge.RecordList = false;
        AllocationGate.AssertZeroAllocation(() =>
        {
            surface.FillRect(4, 4, 8, 8, 0x112233FF);
            _ = uploader.Sync(surface);
        });
        bridge.RecordList = true;

        // Resizing destroys old texture and allocates a new one with updated dimensions.
        int destroyedBefore = bridge.DestroyedTextures.Count;
        surface.Resize(256, 128);
        RhiTextureHandle tex2 = uploader.Sync(surface);
        Assert.NotEqual(tex1, tex2);
        Assert.Equal(destroyedBefore + 1, bridge.DestroyedTextures.Count);
        Assert.Equal(tex1.Value, bridge.DestroyedTextures[^1]);
        Assert.Equal((0u, 0u, 256u, 128u, 256u * 4u), bridge.RegionUploads[^1]);

        uploader.Release(surface.Id);
        Assert.False(uploader.TryGetTexture(surface.Id, out _));
        Assert.Equal(tex2.Value, bridge.DestroyedTextures[^1]);
    }

    private sealed class RecordingRegionWebGpuBridge : IWebGpuNativeBridge
    {
        public bool RecordList { get; set; } = true;
        public List<(uint X, uint Y, uint W, uint H, uint Stride)> RegionUploads { get; } = new();
        public List<uint> DestroyedTextures { get; } = new();
        public byte LastFirstPixelR { get; private set; }
        public byte LastFirstPixelG { get; private set; }
        public byte LastFirstPixelB { get; private set; }
        public byte LastFirstPixelA { get; private set; }

        public string AdapterName => "RecordingRegionWebGpuBridge";
        public bool IsSoftwareAdapter => true;
        public RhiFormat PreferredCanvasFormat => RhiFormat.R8G8B8A8_UNorm;
        public void CreateBuffer(uint handle, in RhiBufferDesc desc) { }
        public void DestroyBuffer(uint handle) { }
        public void WriteBuffer(uint handle, ReadOnlySpan<byte> data, ulong dstOffsetBytes) { }
        public void CreateTexture(uint handle, in RhiTextureDesc desc) { }
        public void DestroyTexture(uint handle) => DestroyedTextures.Add(handle);
        public void WriteTexture2D(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height) { }
        public void WriteTextureRegion2D(uint handle, ReadOnlySpan<byte> rgbaPixels, uint x, uint y, uint width, uint height, uint sourceRowStrideBytes = 0)
        {
            if (RecordList)
            {
                RegionUploads.Add((x, y, width, height, sourceRowStrideBytes));
            }

            if (rgbaPixels.Length >= 4)
            {
                LastFirstPixelR = rgbaPixels[0];
                LastFirstPixelG = rgbaPixels[1];
                LastFirstPixelB = rgbaPixels[2];
                LastFirstPixelA = rgbaPixels[3];
            }
        }
        public void WriteTextureMip(uint handle, ReadOnlySpan<byte> rgbaPixels, uint width, uint height, uint mipLevel) { }
        public void CreateGraphicsPipeline(uint handle, RhiGraphicsPipelineDesc desc) { }
        public void CreateComputePipeline(uint handle, RhiComputePipelineDesc desc) { }
        public void DestroyPipeline(uint handle) { }
        public void ConfigureSurface(string canvasId, uint width, uint height) { }
        public void BeginFrame() { }
        public void SubmitCommandStream(ReadOnlySpan<byte> commandStream) { }
        public void SubmitAndPresent() { }
        public void Dispose() { }
    }
}
