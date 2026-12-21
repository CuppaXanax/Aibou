using System.Globalization;
using Aibou.Content.Generator;
using Aibou.Core.Localization;
using Aibou.UnitTests.Generated;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class LocalizationGeneratorTests
{
    [Fact]
    public void GeneratedAccessors_HandleCultureFallbackArabicPluralizationAndServiceTables()
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-CA");
            Assert.Equal("Bienvenue, Mina !", Strings.Hero.Title("Mina"));
            Assert.Equal("{Ada}", Strings.Hero.Braced("Ada"));
            Assert.Equal("3 ennemis pour Mina", Strings.Hero.EnemyCount(3, "Mina"));
            Assert.Equal("Welcome, Mina!", Strings.Hero.Title(CultureInfo.GetCultureInfo("ja-JP"), "Mina"));
            Assert.Equal("مرحباً، Mina!", Strings.Hero.Title(CultureInfo.GetCultureInfo("ar-EG"), "Mina"));

            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar");
            Assert.Equal("0 أعداء لـMina", Strings.Hero.EnemyCount(0, "Mina"));
            Assert.Equal("1 عدو لـMina", Strings.Hero.EnemyCount(1, "Mina"));
            Assert.Equal("2 عدوان لـMina", Strings.Hero.EnemyCount(2, "Mina"));
            Assert.Equal("3 أعداء لـMina", Strings.Hero.EnemyCount(3, "Mina"));
            Assert.Equal("3 أعداء لـMina", Strings.Hero.EnemyCount(CultureInfo.GetCultureInfo("ar-EG"), 3, "Mina"));
            Assert.Equal("11 عدواً لـMina", Strings.Hero.EnemyCount(11, "Mina"));
            Assert.Equal("100 عدو لـMina", Strings.Hero.EnemyCount(100, "Mina"));

            var service = new LocalizationService(CultureInfo.GetCultureInfo("ar-EG"));
            service.RegisterTable(new StringTable("ar", new Dictionary<string, string>
            {
                ["Hero.Title"] = "أهلاً، {name}!",
                ["Hero.EnemyCount.zero"] = "{count} أعداء لـ{name}",
                ["Hero.EnemyCount.one"] = "{count} عدو لـ{name}",
                ["Hero.EnemyCount.two"] = "{count} عدوان لـ{name}",
                ["Hero.EnemyCount.few"] = "{count} أعداء لـ{name}",
                ["Hero.EnemyCount.many"] = "{count} عدواً لـ{name}",
                ["Hero.EnemyCount.other"] = "{count} عدو لـ{name}"
            }));
            Assert.True(service.TryGet("Hero.EnemyCount.few", out _));
            Assert.Equal("أهلاً، Mina!", Strings.Hero.Title(service, "Mina"));
            Assert.Equal("3 أعداء لـMina", Strings.Hero.EnemyCount(service, 3, "Mina"));

            service.CurrentCulture = CultureInfo.GetCultureInfo("fr-CA");
            service.RegisterTable(new StringTable("fr", new Dictionary<string, string>
            {
                ["Hero.Title"] = "Salut, {name} !",
                ["Hero.EnemyCount.one"] = "{count} adversaire pour {name}",
                ["Hero.EnemyCount.other"] = "{count} adversaires pour {name}"
            }));
            Assert.Equal("Salut, Mina !", Strings.Hero.Title(service, "Mina"));
            Assert.Equal("3 adversaires pour Mina", Strings.Hero.EnemyCount(service, 3, "Mina"));
            Assert.Equal("Jouer", Strings.Menu.Play(service));
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-CA");
            Assert.Equal("Jouer", Strings.Menu.Play());
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void GeneratedFormattingAllocatesOnlyItsReturnedStringForVaryingArguments()
    {
        var names = Enumerable.Range(0, 64).Select(i => "Hero" + i.ToString(CultureInfo.InvariantCulture)).ToArray();
        int[] counts = Enumerable.Range(0, 2_000).Select(i => i % 120).ToArray();
        int[] pluralLengths = counts.Select((count, i) => Strings.Hero.EnemyCount(count, names[i % names.Length]).Length).ToArray();
        var service = new LocalizationService(CultureInfo.GetCultureInfo("en"));
        service.RegisterTable(new StringTable("en", new Dictionary<string, string>
        {
            ["Hero.Title"] = "Welcome, {name}!",
            ["Hero.EnemyCount.one"] = "{count} enemy for {name}",
            ["Hero.EnemyCount.other"] = "{count} enemies for {name}"
        }));
        for (int i = 0; i < 200; i++)
        {
            _ = Strings.Hero.Title(names[i % names.Length]);
            _ = DirectTitle(names[i % names.Length]);
            _ = Strings.Hero.EnemyCount(counts[i % counts.Length], names[i % names.Length]);
            _ = Strings.Hero.Title(service, names[i % names.Length]);
            _ = Strings.Hero.EnemyCount(service, counts[i % counts.Length], names[i % names.Length]);
        }

        long generatedBefore = GC.GetAllocatedBytesForCurrentThread();
        string? generated = null;
        for (int i = 0; i < 2_000; i++)
        {
            generated = Strings.Hero.Title(names[i % names.Length]);
        }
        long generatedBytes = GC.GetAllocatedBytesForCurrentThread() - generatedBefore;
        GC.KeepAlive(generated);

        long baselineBefore = GC.GetAllocatedBytesForCurrentThread();
        string? baseline = null;
        for (int i = 0; i < 2_000; i++)
        {
            baseline = DirectTitle(names[i % names.Length]);
        }
        long baselineBytes = GC.GetAllocatedBytesForCurrentThread() - baselineBefore;
        GC.KeepAlive(baseline);
        Assert.Equal(baselineBytes, generatedBytes);

        long pluralBefore = GC.GetAllocatedBytesForCurrentThread();
        string? plural = null;
        for (int i = 0; i < counts.Length; i++)
        {
            plural = Strings.Hero.EnemyCount(counts[i], names[i % names.Length]);
        }
        long pluralBytes = GC.GetAllocatedBytesForCurrentThread() - pluralBefore;
        GC.KeepAlive(plural);

        long pluralBaselineBefore = GC.GetAllocatedBytesForCurrentThread();
        string? pluralBaseline = null;
        for (int i = 0; i < counts.Length; i++)
        {
            pluralBaseline = new string('x', pluralLengths[i]);
        }
        long pluralBaselineBytes = GC.GetAllocatedBytesForCurrentThread() - pluralBaselineBefore;
        GC.KeepAlive(pluralBaseline);
        Assert.Equal(pluralBaselineBytes, pluralBytes);

        long serviceBefore = GC.GetAllocatedBytesForCurrentThread();
        string? serviceResult = null;
        for (int i = 0; i < 2_000; i++)
        {
            serviceResult = Strings.Hero.Title(service, names[i % names.Length]);
        }
        long serviceBytes = GC.GetAllocatedBytesForCurrentThread() - serviceBefore;
        GC.KeepAlive(serviceResult);
        Assert.Equal(baselineBytes, serviceBytes);

        long servicePluralBefore = GC.GetAllocatedBytesForCurrentThread();
        string? servicePlural = null;
        for (int i = 0; i < counts.Length; i++)
        {
            servicePlural = Strings.Hero.EnemyCount(service, counts[i], names[i % names.Length]);
        }
        long servicePluralBytes = GC.GetAllocatedBytesForCurrentThread() - servicePluralBefore;
        GC.KeepAlive(servicePlural);

        long servicePluralBaselineBefore = GC.GetAllocatedBytesForCurrentThread();
        string? servicePluralBaseline = null;
        for (int i = 0; i < counts.Length; i++)
        {
            servicePluralBaseline = new string('x', pluralLengths[i]);
        }
        long servicePluralBaselineBytes = GC.GetAllocatedBytesForCurrentThread() - servicePluralBaselineBefore;
        GC.KeepAlive(servicePluralBaseline);
        Assert.Equal(servicePluralBaselineBytes, servicePluralBytes);

        AllocationGate.AssertZeroAllocation(() => _ = Strings.Menu.Play(), warmupFrames: 5, measuredFrames: 50);
    }

    [Fact]
    public void MissingGeneratedAccessorFailsTheConsumerCompilation()
    {
        var file = new LocaleFile("game.aibou-locale.json", """
            {"namespace":"Game","className":"Strings","fallbackCulture":"en",
             "cultures":{"en":{"Hero":{"Title":"Hello"}}}}
            """);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(System.IO.Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("Game",
            [CSharpSyntaxTree.ParseText("namespace Game; public static class Consumer { public static string Read() => Strings.Hero.Missing(); }")],
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var driver = CSharpGeneratorDriver.Create([new LocalizationGenerator().AsSourceGenerator()], [file]);
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        Assert.Contains(output.GetDiagnostics(), diagnostic =>
            diagnostic.Id == "CS0117" && diagnostic.GetMessage().Contains("Missing", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("""
        {"namespace":"Game","className":"Strings","fallbackCulture":"en",
         "cultures":{"en":{"Hero":{"Title":"Hi"}},"fr":{"Hero":{"Other":"Salut"}}}}
        """, "missing key")]
    [InlineData("""
        {"namespace":"Game","className":"Strings","fallbackCulture":"en",
         "cultures":{"en":{"Hero":{"Title":"Hi, {name}"}},"fr":{"Hero":{"Title":"Salut"}}}}
        """, "placeholders")]
    [InlineData("""
        {"namespace":"Game","className":"Strings","fallbackCulture":"en",
         "cultures":{"en":{"Hero":{"Count":{"one":"{count}","other":"{count}s"}}},
                     "ar":{"Hero":{"Count":{"one":"{count}","other":"{count}s"}}}}}
        """, "missing the 'zero' form")]
    [InlineData("""
        {"namespace":"Game","className":"Strings","fallbackCulture":"en",
         "cultures":{"en":{"Hero":{"Title":17}}}}
        """, "must be a non-empty string")]
    public void LocaleSchemaErrorsAreReportedAtCompileTime(string json, string message) =>
        AssertLocaleDiagnostic(json, "AIBOUCFG005", message);

    [Theory]
    [InlineData("""
        {"namespace":"Game","className":"Strings","fallbackCulture":"en",
         "cultures":{"en":{"Hero":{"Title":"Hi","Title":"Again"}}}}
        """, "Duplicate localization key")]
    [InlineData("""
        {"namespace":"Game","className":"Strings","fallbackCulture":"en",
         "cultures":{"en":{"__LocaleRuntime":{"Title":"Hi"}}}}
        """, "conflicts with a generated type")]
    public void LocaleApiCollisionsAreReportedAtCompileTime(string json, string message) =>
        AssertLocaleDiagnostic(json, "AIBOUCFG006", message);

    private static void AssertLocaleDiagnostic(string json, string id, string message)
    {
        var file = new LocaleFile("bad.aibou-locale.json", json);
        var driver = CSharpGeneratorDriver.Create([new LocalizationGenerator().AsSourceGenerator()], [file]);
        driver = (CSharpGeneratorDriver)driver.RunGenerators(CSharpCompilation.Create("Game"));
        GeneratorRunResult result = driver.GetRunResult().Results.Single();
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(id, diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(file.Path, diagnostic.Location.GetLineSpan().Path);
        Assert.Contains(message, diagnostic.GetMessage(), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(result.GeneratedSources);
    }

    private static string DirectTitle(string name) =>
        string.Create(name.Length + 10, name, static (destination, state) =>
        {
            "Welcome, ".AsSpan().CopyTo(destination);
            state.AsSpan().CopyTo(destination[9..]);
            destination[^1] = '!';
        });

    private sealed class LocaleFile(string path, string json) : AdditionalText
    {
        public override string Path => path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(json);
    }
}
