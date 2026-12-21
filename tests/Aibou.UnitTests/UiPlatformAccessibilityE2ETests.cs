using Aibou.Core.Accessibility;
using Aibou.Drawing;
using Aibou.GameTest;
using Aibou.GameTest.Rendering;
using Aibou.Platform;
using Aibou.Surfaces;
using Aibou.Platform.Web;
using System.Text.Json;
using Aibou.UI;
using Aibou.Plugin.HarfBuzz;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class UiPlatformAccessibilityE2ETests
{
    [Fact]
    [GameTest(Seed = 8421, TimeoutTicks = 20)]
    public void LivePlatformPreferencesFlowThroughShapedUiFramesAndAccessibilityTree()
    {
        using TrueTypeFontFace face = new(DrawingTypographyTests.CreateMinimalFont());
        using var shaper = new HarfBuzzDrawingTextShaper();
        var root = new UiPanel
        {
            Width = 420,
            Height = 96,
            FlexDirection = UiFlexDirection.Row,
            Gap = 4,
            BackgroundColor = new UiColor(28, 32, 40)
        };
        var ltr = new UiSelectableText("A") { FontFace = face, FontSize = 18, Id = "ltr" };
        var arabic = new UiSelectableText("با")
        {
            FontFace = face,
            FontSize = 18,
            FlowDirection = FlowDirection.RightToLeft,
            Id = "arabic"
        };
        var hebrew = new UiSelectableText("אב")
        {
            FontFace = face,
            FontSize = 18,
            FlowDirection = FlowDirection.RightToLeft,
            Id = "hebrew"
        };
        var cjk = new UiSelectableText("中文") { FontFace = face, FontSize = 18, Id = "cjk" };
        var input = new UiTextBox("IME") { FontFace = face, FontSize = 18, Id = "ime" };
        root.AddChild(ltr);
        root.AddChild(arabic);
        root.AddChild(hebrew);
        root.AddChild(cjk);
        root.AddChild(input);

        using var host = new UiSurfaceHost(new SurfaceId(8421), "platform-accessibility-e2e", 420, 96, root)
        {
            TextShaper = shaper
        };
        var preferences = new MutableAccessibilitySettings();
        var transport = new RecordingTransport();
        using var platform = new FakePlatformSubsystem(preferences, transport);
        var coreSettings = new AccessibilitySettings { MotionScale = 0.4f };
        host.BindPlatform(platform, coreSettings);
        Assert.Same(platform.Clipboard, host.Clipboard);

        var context = new GameTestContext("PlatformAccessibilityUi", seed: 8421);
        context.OnTick += _ => host.UpdateAndRender();
        GameTestResult result = GameScenario.Create("Localized platform UI scene")
            .Given("production HarfBuzz glyph shaping and retained text widgets", _ => host.UpdateAndRender())
            .When("the game frame renders LTR, Arabic, Hebrew, and CJK content", c => c.AdvanceTicks(1))
            .Then("geometry, selection, focus, and platform changes remain correct", _ =>
            {
                Assert.NotNull(transport.Tree?.Root);
                Assert.Equal(5, transport.Tree!.Root!.Children.Count);
                Assert.Equal(FlowDirection.LeftToRight, host.Semantics.Root!.Children[0].ResolvedFlowDirection);
                Assert.Equal(FlowDirection.RightToLeft, host.Semantics.Root.Children[1].ResolvedFlowDirection);
                Assert.Equal(FlowDirection.RightToLeft, host.Semantics.Root.Children[2].ResolvedFlowDirection);
                Assert.Equal(FlowDirection.LeftToRight, host.Semantics.Root.Children[3].ResolvedFlowDirection);
                AssertGlyphsSupported(shaper, face, ltr.Text, DrawingTextDirection.LeftToRight);
                AssertGlyphsSupported(shaper, face, arabic.Text, DrawingTextDirection.RightToLeft);
                AssertGlyphsSupported(shaper, face, hebrew.Text, DrawingTextDirection.RightToLeft);
                AssertGlyphsSupported(shaper, face, cjk.Text, DrawingTextDirection.LeftToRight);

                Assert.Same(ltr, host.FocusManager.FocusNext(root));
                var shiftRight = new SurfaceKeyEvent(KeyCode.Right, true, SurfaceKeyModifiers.Shift);
                host.Surface.HandleKeyEvent(in shiftRight);
                Assert.Equal(1, ltr.SelectionLength);
                Assert.Same(arabic, host.FocusManager.FocusNext(root));
                Assert.Same(hebrew, host.FocusManager.FocusNext(root));
                Assert.Same(cjk, host.FocusManager.FocusNext(root));

                float originalWidth = ltr.LayoutRect.Width;
                host.FocusManager.SetFocus(input);
                host.UpdateAndRender();
                Assert.True(transport.TextInput.HasValue, "Focused editable text should publish an IME session.");
                AccessibilityRect originalCaretBounds = transport.TextInput!.Value.CaretBounds;

                preferences.TextScaleFactor = 2f;
                preferences.PrefersReducedMotion = true;
                preferences.HighContrast = true;
                preferences.ColorBlindFilterMode = ColorBlindFilterMode.Deuteranopia;
                host.UpdateAndRender();
                float scaledWidth = ltr.LayoutRect.Width;
                Assert.True(scaledWidth >= originalWidth * 1.9f, $"Expected scaled width near 2x; was {originalWidth} -> {scaledWidth}.");
                Assert.NotEqual(originalCaretBounds.X, transport.TextInput!.Value.CaretBounds.X);
                Assert.True(transport.TextInput.Value.CaretBounds.Width > originalCaretBounds.Width);
                Assert.True(transport.TextInput.Value.CaretBounds.Height > originalCaretBounds.Height);
                Assert.Equal(0f, coreSettings.EffectiveMotionScale);
                Assert.Equal(2f, coreSettings.SubtitleScale);
                Assert.True(coreSettings.HighContrast);
                Assert.Equal(ColorBlindMode.DeuteranopiaCorrection, coreSettings.ColorBlindMode);
                Assert.Equal(1f, coreSettings.ColorBlindStrength);
                Assert.Equal(UiColor.Black, ReadPixel(host.Surface, 410, 80));

                preferences.TextScaleFactor = 1f;
                preferences.PrefersReducedMotion = false;
                preferences.HighContrast = false;
                preferences.ColorBlindFilterMode = ColorBlindFilterMode.None;
                host.UpdateAndRender();
                Assert.Equal(originalWidth, ltr.LayoutRect.Width);
                Assert.Equal(0.4f, coreSettings.EffectiveMotionScale);
                Assert.Equal(ColorBlindMode.None, coreSettings.ColorBlindMode);
                Assert.Equal(0f, coreSettings.ColorBlindStrength);

                preferences.TextScaleFactor = 2f;
                host.UpdateAndRender();
                Assert.Equal(scaledWidth, ltr.LayoutRect.Width);

                byte[] rgba = host.Surface.ReadRgba8Pixels().ToArray();
                GameTestVisualCapture.AssertFrameNotBlank(new GameTestFrameCapture(420, 96, rgba), minDistinctColors: 2);
                Assert.Contains(transport.Tree!.Root!.Children, node => node.Id == "ime" && node.Role == PlatformAccessibilityRole.TextBox);
            })
            .Run(context);

        Assert.True(result.Passed, result.FailureMessage);
        Assert.True(result.TicksExecuted >= 1);
    }


    [Fact]
    public void WebAccessibilityTransportSerializerEmitsTheBrowserDomTreeShape()
    {
        var button = new AccessibilityNodeSnapshot(
            Guid.Parse("f8b6a51a-2db1-44db-9035-cf3280fbc213"),
            "start",
            PlatformAccessibilityRole.Button,
            "Start",
            string.Empty,
            PlatformAccessibilityState.Focused,
            PlatformAccessibilityAction.Invoke | PlatformAccessibilityAction.Focus,
            new AccessibilityRect(2, 3, 60, 24),
            0,
            PlatformAccessibilityPoliteness.Off,
            flowDirection: PlatformAccessibilityFlowDirection.LeftToRight);
        var text = new AccessibilityNodeSnapshot(
            Guid.Parse("d008b6d2-184e-4e15-95e3-1b73ee01f214"),
            "input",
            PlatformAccessibilityRole.TextBox,
            "Name",
            "A",
            PlatformAccessibilityState.Required,
            PlatformAccessibilityAction.Focus | PlatformAccessibilityAction.SetValue,
            new AccessibilityRect(2, 30, 80, 24),
            0,
            PlatformAccessibilityPoliteness.Off,
            flowDirection: PlatformAccessibilityFlowDirection.RightToLeft);
        var liveRegion = new AccessibilityNodeSnapshot(
            Guid.Parse("e1144be4-e702-4c9e-9300-abc2c4fa6c45"),
            "status",
            PlatformAccessibilityRole.LiveRegion,
            "Status",
            "Ready",
            PlatformAccessibilityState.Busy,
            PlatformAccessibilityAction.None,
            new AccessibilityRect(0, 0, 80, 16),
            0,
            PlatformAccessibilityPoliteness.Polite,
            flowDirection: PlatformAccessibilityFlowDirection.LeftToRight);
        var root = new AccessibilityNodeSnapshot(
            Guid.Parse("aa7b83b2-3bc1-4a2d-bc4c-9f4f6b2bb1f4"),
            string.Empty,
            PlatformAccessibilityRole.Panel,
            "Form",
            string.Empty,
            PlatformAccessibilityState.None,
            PlatformAccessibilityAction.None,
            new AccessibilityRect(0, 0, 160, 64),
            0,
            PlatformAccessibilityPoliteness.Off,
            [button, text, liveRegion],
            PlatformAccessibilityFlowDirection.LeftToRight);
        string serialized = WebPlatformAccessibilityTransport.SerializeTree(new AccessibilityTreeSnapshot(7, root));
        string fixture = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "platform-accessibility-tree.json")).Trim();
        Assert.Equal(fixture, serialized);
        using JsonDocument document = JsonDocument.Parse(serialized);
        JsonElement serializedRoot = document.RootElement.GetProperty("root");
        JsonElement serializedText = serializedRoot.GetProperty("children")[1];

        Assert.Equal("7", document.RootElement.GetProperty("version").GetString());
        Assert.Equal("input", serializedText.GetProperty("id").GetString());
        Assert.Equal("Name", serializedText.GetProperty("label").GetString());
        Assert.Equal("A", serializedText.GetProperty("value").GetString());
        Assert.Equal((int)PlatformAccessibilityRole.TextBox, serializedText.GetProperty("role").GetInt32());
        Assert.Equal((int)PlatformAccessibilityFlowDirection.RightToLeft, serializedText.GetProperty("flowDirection").GetInt32());
        Assert.Equal(80, serializedText.GetProperty("bounds").GetProperty("width").GetInt32());
    }

    private static void AssertGlyphsSupported(
        HarfBuzzDrawingTextShaper shaper,
        IDrawingFontFace face,
        string text,
        DrawingTextDirection direction)
    {
        DrawingGlyphRun run = shaper.Shape(text.AsSpan(), new DrawingTextStyle(face, 18, DrawingColor.White)
        {
            Direction = direction
        });
        Assert.NotEmpty(run.Glyphs.ToArray());
        Assert.All(run.Glyphs.ToArray(), glyph => Assert.NotEqual(0u, glyph.GlyphId));
    }

    [Fact]
    public void BoundHostCleanFramePathPassesOriginalZeroAllocationGate()
    {
        var root = new UiPanel { Width = 160, Height = 48 };
        root.AddChild(new UiText("Steady state") { Width = 120, Height = 24 });
        using var host = new UiSurfaceHost(new SurfaceId(8422), "platform-clean-frame", 160, 48, root);
        using var platform = new FakePlatformSubsystem(new MutableAccessibilitySettings(), new RecordingTransport());
        host.BindPlatform(platform);
        Assert.True(host.UpdateAndRender());

        AllocationGate.AssertZeroAllocation(() => { _ = host.UpdateAndRender(); }, warmupFrames: 120, measuredFrames: 300);
    }

    private static UiColor ReadPixel(PixelSurface surface, int x, int y)
    {
        ReadOnlySpan<byte> pixels = surface.ReadRgba8Pixels();
        int offset = ((y * surface.Width) + x) * 4;
        return new UiColor(pixels[offset], pixels[offset + 1], pixels[offset + 2], pixels[offset + 3]);
    }

    private sealed class MutableAccessibilitySettings : IAccessibilitySettings
    {
        public float DpiScale { get; set; } = 1f;
        public float TextScaleFactor { get; set; } = 1f;
        public bool PrefersReducedMotion { get; set; }
        public bool HighContrast { get; set; }
        public ColorBlindFilterMode ColorBlindFilterMode { get; set; }
    }

    private sealed class FakePlatformSubsystem(
        IAccessibilitySettings preferences,
        IPlatformAccessibilityTransport transport) : IPlatformSubsystem
    {
        public string Name => "TestPlatform";
        public IWindow Window => null!;
        public IInputState Input => null!;
        public IAccessibilitySettings AccessibilitySettings => preferences;
        public IClipboard Clipboard { get; } = new TestClipboard();
        public IPlatformAccessibilityTransport? AccessibilityTransport => transport;
        public void Initialize(Aibou.Core.Hosting.IAibouServiceProvider services) { }
        public void Tick(Aibou.Core.Hosting.FrameContext context) { }
        public void Shutdown() { }
        public void Dispose() { }
    }

    private sealed class TestClipboard : IClipboard
    {
        public ValueTask<string?> ReadTextAsync() => ValueTask.FromResult<string?>(string.Empty);
        public ValueTask<bool> WriteTextAsync(string text) => ValueTask.FromResult(true);
    }

    private sealed class RecordingTransport : IPlatformAccessibilityTransport
    {
        private Func<AccessibilityActionRequest, bool>? _actionHandler;
        private Func<AccessibilityTextEditEvent, bool>? _textEditHandler;

        public AccessibilityTreeSnapshot? Tree { get; private set; }
        public AccessibilityTextInputSnapshot? TextInput { get; private set; }

        public bool Attach(
            AccessibilityTreeSnapshot tree,
            Func<AccessibilityActionRequest, bool> actionHandler,
            Func<AccessibilityTextEditEvent, bool> textEditHandler)
        {
            _actionHandler = actionHandler;
            _textEditHandler = textEditHandler;
            Tree = tree;
            return true;
        }

        public bool UpdateTree(AccessibilityTreeSnapshot tree)
        {
            Tree = tree;
            return true;
        }

        public bool Announce(AccessibilityAnnouncement announcement) => true;
        public bool BeginTextInput(AccessibilityTextInputSnapshot snapshot)
        {
            TextInput = snapshot;
            return true;
        }

        public bool UpdateTextInput(AccessibilityTextInputSnapshot snapshot)
        {
            TextInput = snapshot;
            return true;
        }

        public void EndTextInput(Guid stableId) => TextInput = null;
        public void Detach()
        {
            _actionHandler = null;
            _textEditHandler = null;
            TextInput = null;
        }
    }
}
