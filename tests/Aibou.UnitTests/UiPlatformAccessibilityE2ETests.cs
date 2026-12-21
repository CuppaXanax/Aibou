using System.Text.Json;
using Aibou.Core.Accessibility;
using Aibou.Drawing;
using Aibou.GameTest;
using Aibou.GameTest.Rendering;
using Aibou.Platform;
using Aibou.Surfaces;
using Aibou.Platform.Web;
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
            Width = 600,
            Height = 112,
            FlexDirection = UiFlexDirection.Row,
            Gap = 8,
            BackgroundColor = new UiColor(28, 32, 40),
            Id = "root",
            AccessibleLabel = "Localized UI"
        };
        var ltr = new UiSelectableText("AA")
        {
            FontFace = face,
            FontSize = 18,
            Id = "ltr",
            AccessibleValue = "AA",
            TextColor = UiColor.Red
        };
        var arabic = new UiSelectableText("با")
        {
            FontFace = face,
            FontSize = 18,
            FlowDirection = FlowDirection.RightToLeft,
            Id = "arabic",
            AccessibleValue = "با",
            TextColor = UiColor.Green
        };
        var hebrew = new UiSelectableText("אב")
        {
            FontFace = face,
            FontSize = 18,
            FlowDirection = FlowDirection.RightToLeft,
            Id = "hebrew",
            AccessibleValue = "אב",
            TextColor = UiColor.Blue
        };
        var cjk = new UiSelectableText("中文")
        {
            FontFace = face,
            FontSize = 18,
            Id = "cjk",
            AccessibleValue = "中文",
            TextColor = new UiColor(200, 80, 220)
        };
        var input = new UiTextBox("A")
        {
            FontFace = face,
            FontSize = 18,
            Id = "ime",
            AccessibleLabel = "Input"
        };
        root.AddChild(ltr);
        root.AddChild(arabic);
        root.AddChild(hebrew);
        root.AddChild(cjk);
        root.AddChild(input);

        using var host = new UiSurfaceHost(new SurfaceId(8421), "platform-accessibility-e2e", 600, 112, root)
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
                AssertGlyphsSupported(shaper, face, input.Text, DrawingTextDirection.LeftToRight);

                Assert.Same(ltr, host.FocusManager.FocusNext(root));
                var shiftRight = new SurfaceKeyEvent(KeyCode.Right, true, SurfaceKeyModifiers.Shift);
                host.Surface.HandleKeyEvent(in shiftRight);
                Assert.Equal(1, ltr.SelectionLength);
                Assert.Same(arabic, host.FocusManager.FocusNext(root));
                Assert.Same(hebrew, host.FocusManager.FocusNext(root));
                Assert.Same(cjk, host.FocusManager.FocusNext(root));

                float originalWidth = ltr.LayoutRect.Width;
                host.FocusManager.SetFocus(input);
                input.Select(0, 1);
                input.CompositionText = "A";
                input.CompositionStart = 1;
                host.UpdateAndRender();
                Assert.True(transport.TextInput.HasValue, "Focused editable text should publish an IME session.");
                Assert.Equal("A", transport.TextInput!.Value.Text);
                Assert.Equal("A", transport.TextInput.Value.CompositionText);
                Assert.Equal(1, transport.TextInput.Value.SelectionLength);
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
                Assert.Equal(UiColor.Black, ReadPixel(host.Surface, 590, 100));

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

                Assert.Equal(1, ltr.SelectionLength);
                Assert.Same(input, host.FocusManager.FocusedElement);
                Assert.True(transport.TextInput.HasValue);
                Assert.Equal("A", transport.TextInput!.Value.CompositionText);
                AssertRtlClusterOrder(shaper, face, arabic.Text);
                AssertRtlClusterOrder(shaper, face, hebrew.Text);
                AssertForegroundPixels(host.Surface, ltr, UiColor.Red);
                AssertForegroundPixels(host.Surface, arabic, UiColor.Green);
                AssertForegroundPixels(host.Surface, hebrew, UiColor.Blue);
                AssertForegroundPixels(host.Surface, cjk, new UiColor(200, 80, 220));

                AccessibilityTreeSnapshot publishedTree = Assert.IsType<AccessibilityTreeSnapshot>(transport.Tree);
                AssertPublishedTreeMatchesFixture(publishedTree);
                byte[] rgba = host.Surface.ReadRgba8Pixels().ToArray();
                GameTestVisualCapture.AssertFrameNotBlank(new GameTestFrameCapture(600, 112, rgba), minDistinctColors: 2);

                Assert.True(host.AccessibilityBridge is PlatformAccessibilityBridge { IsAttached: true });
                Assert.True(transport.IsAttached);
                Assert.Equal(transport.Tree!.Version, publishedTree.Version);
                ulong semanticVersion = publishedTree.Version;
                int treeUpdateCount = transport.TreeUpdateCount;
                int textInputUpdateCount = transport.TextInputUpdateCount;
                AllocationGate.AssertZeroAllocation(() =>
                {
                    root.MarkVisualDirty();
                    if (!host.UpdateAndRender())
                    {
                        throw new InvalidOperationException("The forced visual redraw did not render.");
                    }
                }, warmupFrames: 120, measuredFrames: 300);
                Assert.Equal(semanticVersion, transport.Tree!.Version);
                Assert.Equal(treeUpdateCount, transport.TreeUpdateCount);
                Assert.Equal(textInputUpdateCount, transport.TextInputUpdateCount);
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
        string fixture = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "platform-web-dom-tree.json")).Trim();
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
    public void PlatformRebindUnbindDisposeAndInsertedNodesTrackLivePreferences()
    {
        var root = new UiPanel { Width = 240, Height = 80 };
        var input = new UiTextBox("A") { FontSize = 12 };
        root.AddChild(input);
        var originalClipboard = new TestClipboard();
        var host = new UiSurfaceHost(new SurfaceId(8422), "platform-rebind", 240, 80, root)
        {
            Clipboard = originalClipboard
        };
        host.FocusManager.SetFocus(input);
        var firstPreferences = new MutableAccessibilitySettings { TextScaleFactor = 2f };
        var firstTransport = new RecordingTransport();
        using var firstPlatform = new FakePlatformSubsystem(firstPreferences, firstTransport);
        host.BindPlatform(firstPlatform);
        host.UpdateAndRender();
        Assert.Same(firstPlatform.Clipboard, host.Clipboard);
        Assert.True(firstTransport.IsAttached);
        float scaledInputCaretHeight = firstTransport.TextInput!.Value.CaretBounds.Height;

        var inserted = new UiTextBox("A") { FontSize = 14 };
        root.AddChild(inserted);
        host.FocusManager.SetFocus(inserted);
        host.UpdateAndRender();
        Assert.True(firstTransport.TextInput!.Value.CaretBounds.Height > scaledInputCaretHeight);
        host.FocusManager.SetFocus(input);
        host.UpdateAndRender();
        scaledInputCaretHeight = firstTransport.TextInput!.Value.CaretBounds.Height;

        firstPreferences.TextScaleFactor = float.NaN;
        host.UpdateAndRender();
        float unscaledInputCaretHeight = firstTransport.TextInput!.Value.CaretBounds.Height;
        Assert.InRange(unscaledInputCaretHeight, scaledInputCaretHeight / 2f - 0.1f, scaledInputCaretHeight / 2f + 0.1f);
        firstPreferences.TextScaleFactor = float.PositiveInfinity;
        host.UpdateAndRender();
        Assert.Equal(unscaledInputCaretHeight, firstTransport.TextInput!.Value.CaretBounds.Height);

        var secondPreferences = new MutableAccessibilitySettings { TextScaleFactor = 3f };
        var secondTransport = new RecordingTransport();
        using var secondPlatform = new FakePlatformSubsystem(secondPreferences, secondTransport);
        host.BindPlatform(secondPlatform);
        Assert.False(firstTransport.IsAttached);
        Assert.True(secondTransport.IsAttached);
        Assert.Same(secondPlatform.Clipboard, host.Clipboard);
        Assert.InRange(secondTransport.TextInput!.Value.CaretBounds.Height,
            unscaledInputCaretHeight * 3f - 0.1f, unscaledInputCaretHeight * 3f + 0.1f);

        host.UnbindPlatform();
        Assert.False(secondTransport.IsAttached);
        Assert.Same(originalClipboard, host.Clipboard);
        Assert.Null(host.AccessibilityBridge);

        var finalTransport = new RecordingTransport();
        using var finalPlatform = new FakePlatformSubsystem(
            new MutableAccessibilitySettings(), finalTransport);
        host.BindPlatform(finalPlatform);
        Assert.True(finalTransport.IsAttached);
        host.Dispose();
        Assert.False(finalTransport.IsAttached);
        host.Dispose();
        Assert.Equal(1, finalTransport.DetachCount);
    }

    private static void AssertPublishedTreeMatchesFixture(AccessibilityTreeSnapshot tree)
    {
        string serialized = WebPlatformAccessibilityTransport.SerializeTree(tree);
        using JsonDocument actualDocument = JsonDocument.Parse(serialized);
        using JsonDocument fixtureDocument = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "platform-accessibility-tree.json")));
        AssertTreeProjectionMatches(
            actualDocument.RootElement.GetProperty("root"),
            fixtureDocument.RootElement.GetProperty("root"));
    }

    private static void AssertTreeProjectionMatches(JsonElement actual, JsonElement expected)
    {
        Assert.Equal(expected.GetProperty("id").GetString(), actual.GetProperty("id").GetString());
        Assert.Equal(expected.GetProperty("role").GetInt32(), actual.GetProperty("role").GetInt32());
        Assert.Equal(expected.GetProperty("label").GetString(), actual.GetProperty("label").GetString());
        Assert.Equal(expected.GetProperty("value").GetString(), actual.GetProperty("value").GetString());
        Assert.Equal(expected.GetProperty("flowDirection").GetInt32(), actual.GetProperty("flowDirection").GetInt32());

        JsonElement expectedChildren = expected.GetProperty("children");
        JsonElement actualChildren = actual.GetProperty("children");
        Assert.Equal(expectedChildren.GetArrayLength(), actualChildren.GetArrayLength());
        for (int i = 0; i < expectedChildren.GetArrayLength(); i++)
        {
            AssertTreeProjectionMatches(actualChildren[i], expectedChildren[i]);
        }
    }

    private static void AssertRtlClusterOrder(
        HarfBuzzDrawingTextShaper shaper,
        IDrawingFontFace face,
        string text)
    {
        DrawingGlyphRun glyphRun = shaper.Shape(text.AsSpan(), new DrawingTextStyle(face, 36, DrawingColor.White)
        {
            Direction = DrawingTextDirection.RightToLeft
        });
        Assert.Equal(text.Length, glyphRun.Clusters.Length);
        for (int i = 0; i < glyphRun.Clusters.Length; i++)
        {
            Assert.Equal(text.Length - i - 1, glyphRun.Clusters.Span[i].CharacterIndex);
        }

        Assert.True(glyphRun.Clusters.Span[0].LeadingX > glyphRun.Clusters.Span[0].TrailingX);
    }

    private static void AssertForegroundPixels(PixelSurface surface, UiText text, UiColor expected)
    {
        ReadOnlySpan<byte> pixels = surface.ReadRgba8Pixels();
        int left = Math.Clamp((int)MathF.Floor(text.LayoutRect.X), 0, surface.Width);
        int top = Math.Clamp((int)MathF.Floor(text.LayoutRect.Y), 0, surface.Height);
        int right = Math.Clamp((int)MathF.Ceiling(text.LayoutRect.Right), left, surface.Width);
        int bottom = Math.Clamp((int)MathF.Ceiling(text.LayoutRect.Bottom), top, surface.Height);
        int matchCount = 0;
        for (int y = top; y < bottom; y++)
        {
            for (int x = left; x < right; x++)
            {
                int offset = ((y * surface.Width) + x) * 4;
                if (pixels[offset] == expected.R &&
                    pixels[offset + 1] == expected.G &&
                    pixels[offset + 2] == expected.B &&
                    pixels[offset + 3] == expected.A)
                {
                    matchCount++;
                }
            }
        }

        Assert.True(matchCount > 0, $"Expected {expected} foreground pixels inside {text.Id}.");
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
        IPlatformAccessibilityTransport? transport,
        IClipboard? clipboard = null) : IPlatformSubsystem
    {
        public string Name => "TestPlatform";
        public IWindow Window => null!;
        public IInputState Input => null!;
        public IAccessibilitySettings AccessibilitySettings => preferences;
        public IClipboard Clipboard { get; } = clipboard ?? new TestClipboard();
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
        public bool IsAttached { get; private set; }
        public int TreeUpdateCount { get; private set; }
        public int TextInputUpdateCount { get; private set; }
        public int DetachCount { get; private set; }

        public bool Attach(
            AccessibilityTreeSnapshot tree,
            Func<AccessibilityActionRequest, bool> actionHandler,
            Func<AccessibilityTextEditEvent, bool> textEditHandler)
        {
            _actionHandler = actionHandler;
            _textEditHandler = textEditHandler;
            Tree = tree;
            IsAttached = true;
            return true;
        }

        public bool UpdateTree(AccessibilityTreeSnapshot tree)
        {
            Tree = tree;
            TreeUpdateCount++;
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
            TextInputUpdateCount++;
            return true;
        }

        public void EndTextInput(Guid stableId) => TextInput = null;
        public void Detach()
        {
            if (IsAttached)
            {
                DetachCount++;
            }

            IsAttached = false;
            _actionHandler = null;
            _textEditHandler = null;
            TextInput = null;
        }
    }
}
