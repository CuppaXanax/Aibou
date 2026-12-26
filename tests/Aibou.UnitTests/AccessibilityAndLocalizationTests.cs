using System.Globalization;
using Aibou.Core.Accessibility;
using Aibou.Core.Hosting;
using Aibou.Core.Localization;
using Aibou.Rendering;
using Aibou.Rendering.Shaders;
using Xunit;

namespace Aibou.UnitTests;

/// <summary>
/// Verifies accessibility preferences, color-vision post-processing shader codegen, and culture-aware localization.
/// </summary>
public sealed class AccessibilityAndLocalizationTests
{
    [Fact]
    public void AccessibilitySettings_EffectiveMotionScaleAndClamping_BehaveAsExpected()
    {
        var settings = new AccessibilitySettings();

        Assert.Equal(ColorBlindMode.None, settings.ColorBlindMode);
        Assert.Equal(1.0f, settings.ColorBlindStrength);
        Assert.False(settings.ReducedMotion);
        Assert.Equal(1.0f, settings.MotionScale);
        Assert.Equal(1.0f, settings.EffectiveMotionScale);
        Assert.Equal(1.0f, settings.SubtitleScale);
        Assert.False(settings.HighContrast);

        settings.MotionScale = 0.5f;
        Assert.Equal(0.5f, settings.EffectiveMotionScale);

        settings.ReducedMotion = true;
        Assert.Equal(0.0f, settings.EffectiveMotionScale);

        settings.ReducedMotion = false;
        Assert.Equal(0.5f, settings.EffectiveMotionScale);

        settings.ColorBlindStrength = -0.25f;
        Assert.Equal(0.0f, settings.ColorBlindStrength);

        settings.ColorBlindStrength = 2.5f;
        Assert.Equal(1.0f, settings.ColorBlindStrength);

        settings.ColorBlindStrength = 0.65f;
        Assert.Equal(0.65f, settings.ColorBlindStrength);
    }

    [Fact]
    public void AccessibilityAndLocalization_CanRegisterAsHostSingletons()
    {
        var accessibility = new AccessibilitySettings
        {
            ColorBlindMode = ColorBlindMode.DeuteranopiaCorrection,
            ReducedMotion = true
        };
        var localization = new LocalizationService();

        using IAibouHost host = AibouHostBuilder.Create()
            .AddSingleton(accessibility)
            .AddSingleton<ILocalizationService>(localization)
            .Build();

        Assert.Same(accessibility, host.Services.GetRequiredService<AccessibilitySettings>());
        Assert.Same(localization, host.Services.GetRequiredService<ILocalizationService>());
    }

    [Fact]
    public void LocalizationService_FallbackChain_ResolvesExactThenLanguageThenDefaultThenKey()
    {
        var service = new LocalizationService(CultureInfo.GetCultureInfo("ja-JP"));

        service.RegisterTable(new StringTable("en", new Dictionary<string, string>
        {
            ["menu.start"] = "Start",
            ["menu.options"] = "Options",
            ["menu.quit"] = "Quit"
        }));
        service.RegisterTable(new StringTable("ja", new Dictionary<string, string>
        {
            ["menu.start"] = "開始",
            ["menu.options"] = "設定"
        }));
        service.RegisterTable(new StringTable("ja-JP", new Dictionary<string, string>
        {
            ["menu.start"] = "ゲーム開始"
        }));

        // Exact culture match (ja-JP)
        Assert.Equal("ゲーム開始", service.Get("menu.start"));

        // Two-letter ISO language fallback (ja)
        Assert.Equal("設定", service.Get("menu.options"));

        // Default fallback table (en)
        Assert.Equal("Quit", service.Get("menu.quit"));

        // Missing key returns key itself and TryGet returns false
        Assert.Equal("menu.missing", service.Get("menu.missing"));
        Assert.False(service.TryGet("menu.missing", out string missingValue));
        Assert.Equal(string.Empty, missingValue);
    }

    [Fact]
    public void LocalizationService_RegisterTable_HotSwapsEntriesLive()
    {
        var service = new LocalizationService(CultureInfo.GetCultureInfo("en"));
        service.RegisterTable(new StringTable("en", new Dictionary<string, string>
        {
            ["hud.score"] = "Score"
        }));

        Assert.Equal("Score", service.Get("hud.score"));

        service.RegisterTable(new StringTable("en", new Dictionary<string, string>
        {
            ["hud.score"] = "Total Score"
        }));

        Assert.Equal("Total Score", service.Get("hud.score"));
    }

    [Fact]
    public void LocalizationService_CultureChanged_RaisesOnlyWhenCultureChanges()
    {
        var service = new LocalizationService(CultureInfo.GetCultureInfo("en"));
        var observed = new List<string>();
        service.CultureChanged += c => observed.Add(c.Name);

        service.CurrentCulture = CultureInfo.GetCultureInfo("en");
        Assert.Empty(observed);

        service.CurrentCulture = CultureInfo.GetCultureInfo("ja-JP");
        service.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");

        Assert.Equal(["ja-JP", "fr-FR"], observed);
    }

    [Fact]
    public void LocalizationService_Format_UsesActiveCulture()
    {
        var service = new LocalizationService(CultureInfo.GetCultureInfo("en-US"));
        service.RegisterTable(new StringTable("en", new Dictionary<string, string>
        {
            ["hud.fps"] = "{0:F1} FPS"
        }));

        Assert.Equal("60.5 FPS", service.Format("hud.fps", 60.5));

        service.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        Assert.Equal("60,5 FPS", service.Format("hud.fps", 60.5));
    }

    [Fact]
    public void LocalizationService_TryGet_IsZeroAllocationInSteadyState()
    {
        var service = new LocalizationService(CultureInfo.GetCultureInfo("ja-JP"));
        service.RegisterTable(new StringTable("en", new Dictionary<string, string>
        {
            ["hud.ready"] = "Ready"
        }));
        service.RegisterTable(new StringTable("ja", new Dictionary<string, string>
        {
            ["hud.ready"] = "準備完了"
        }));

        // Warmup
        Assert.True(service.TryGet("hud.ready", out _));

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            Assert.True(service.TryGet("hud.ready", out string value));
            Assert.Equal("準備完了", value);
        }
        long after = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0L, after - before);
    }

    [Fact]
    public void PostProcessShader_EmitsColorBlindFilterInHlslAndWgsl_AndRenderSceneDefaultsToNone()
    {
        var scene = new RenderScene();
        Assert.Equal(ColorBlindMode.None, scene.ColorBlindMode);
        Assert.Equal(1.0f, scene.ColorBlindStrength);

        Assert.Contains("ColorBlindMode", BuiltInShaders.PostProcessHlsl, StringComparison.Ordinal);
        Assert.Contains("ColorBlindStrength", BuiltInShaders.PostProcessHlsl, StringComparison.Ordinal);
        Assert.Contains("ApplyColorBlindFilter", BuiltInShaders.PostProcessHlsl, StringComparison.Ordinal);

        Assert.Contains("ColorBlindMode", BuiltInShaders.PostProcessWgsl, StringComparison.Ordinal);
        Assert.Contains("ColorBlindStrength", BuiltInShaders.PostProcessWgsl, StringComparison.Ordinal);
        Assert.Contains("ApplyColorBlindFilter", BuiltInShaders.PostProcessWgsl, StringComparison.Ordinal);
        Assert.Contains("FilmGrainIntensity", BuiltInShaders.PostProcessHlsl, StringComparison.Ordinal);
        Assert.Contains("ChromaticAberration", BuiltInShaders.PostProcessHlsl, StringComparison.Ordinal);
        Assert.Contains("LensDistortion", BuiltInShaders.PostProcessHlsl, StringComparison.Ordinal);
        Assert.Contains("LensFlareIntensity", BuiltInShaders.PostProcessHlsl, StringComparison.Ordinal);
        Assert.Contains("ApplyFilmGrain", BuiltInShaders.PostProcessWgsl, StringComparison.Ordinal);
        Assert.Contains("SamplePostHdr", BuiltInShaders.PostProcessWgsl, StringComparison.Ordinal);
    }
}
