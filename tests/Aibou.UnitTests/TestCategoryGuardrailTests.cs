using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace Aibou.UnitTests;

/// <summary>
/// Keeps <see cref="TestCategory"/> trustworthy as a filter: every trait names a known category through the constants,
/// and tests that create a GPU device carry <see cref="TestCategory.Gpu"/> so the inner loop never needs one.
/// </summary>
public sealed partial class TestCategoryGuardrailTests
{
    private static readonly string[] TestRoots = ["tests/Aibou.UnitTests", "tests/Aibou.IntegrationTests", "tests/Aibou.GameApplication.Tests"];

    [Fact]
    public void Traits_UseKnownTestCategoryConstants()
    {
        string root = FindRepoRoot();
        HashSet<string> known = typeof(TestCategory)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.Name != nameof(TestCategory.Name))
            .Select(f => f.Name)
            .ToHashSet(StringComparer.Ordinal);
        var offenders = new List<string>();
        foreach (string file in EnumerateTestSources(root))
        {
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                foreach (Match trait in TraitPattern().Matches(lines[i]))
                {
                    Match category = CategoryTraitPattern().Match(trait.Value);
                    if (!category.Success || !known.Contains(category.Groups["value"].Value))
                    {
                        offenders.Add($"{Relative(root, file)}({i + 1}): {trait.Value}");
                    }
                }
            }
        }

        Assert.True(offenders.Count == 0,
            $"Use [Trait(TestCategory.Name, TestCategory.<{string.Join('|', known.Order(StringComparer.Ordinal))}>)] (tests/Shared/TestCategory.cs):"
            + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void TestsThatCreateGpuDevices_AreCategorizedGpu()
    {
        string root = FindRepoRoot();
        List<string> offenders = EnumerateTestSources(root)
            .Where(file =>
            {
                string text = File.ReadAllText(file);
                return TestMethodPattern().IsMatch(text)
                    && GpuDevicePattern().IsMatch(text)
                    && !DeclaresGpuCategory(file, text);
            })
            .Select(file => Relative(root, file))
            .ToList();

        Assert.True(offenders.Count == 0,
            "Tests that create a D3D12 or Vulkan device need [Trait(TestCategory.Name, TestCategory.Gpu)] on the class or method:"
            + Environment.NewLine + string.Join(Environment.NewLine, offenders));
    }

    /// <summary>A partial class declares its category once, in the file named after the class.</summary>
    private static bool DeclaresGpuCategory(string file, string text)
    {
        const string category = "TestCategory.Gpu";
        string primary = Path.Combine(Path.GetDirectoryName(file)!, Path.GetFileName(file).Split('.')[0] + ".cs");
        return text.Contains(category, StringComparison.Ordinal)
            || (text.Contains(" partial class ", StringComparison.Ordinal)
                && File.Exists(primary)
                && File.ReadAllText(primary).Contains(category, StringComparison.Ordinal));
    }

    private static IEnumerable<string> EnumerateTestSources(string root)
    {
        foreach (string testRoot in TestRoots)
        {
            string dir = Path.Combine(root, testRoot);
            foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                string relative = Relative(root, file);
                if (!relative.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    && !relative.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
                    && !relative.EndsWith($"/{nameof(TestCategoryGuardrailTests)}.cs", StringComparison.Ordinal))
                {
                    yield return file;
                }
            }
        }
    }

    private static string Relative(string root, string file) => Path.GetRelativePath(root, file).Replace('\\', '/');

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir, "Aibou.slnx")))
            {
                return dir;
            }

            dir = Path.GetDirectoryName(dir);
        }

        throw new InvalidOperationException("Could not locate the repository root (Aibou.slnx).");
    }

    [GeneratedRegex(@"\[\s*(Xunit\.)?Trait(Attribute)?\s*\([^\]]*\]", RegexOptions.CultureInvariant)]
    private static partial Regex TraitPattern();

    [GeneratedRegex(@"^\[\s*Trait\s*\(\s*TestCategory\.Name\s*,\s*TestCategory\.(?<value>\w+)\s*\)\s*\]$", RegexOptions.CultureInvariant)]
    private static partial Regex CategoryTraitPattern();

    [GeneratedRegex(@"\[\s*(Fact|Theory)\b", RegexOptions.CultureInvariant)]
    private static partial Regex TestMethodPattern();

    [GeneratedRegex(@"\b(D3D12RHIDevice|VulkanRHIDevice)\b(?!\.GetOutputModePreference\b)", RegexOptions.CultureInvariant)]
    private static partial Regex GpuDevicePattern();
}
