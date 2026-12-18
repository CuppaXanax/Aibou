namespace Aibou.Testing;

/// <summary>
/// xUnit trait values that say what a test needs from the machine running it. Apply as
/// <c>[Trait(TestCategory.Name, TestCategory.Gpu)]</c> on a test class or method. Untagged tests must be fast and
/// hermetic: no GPU, no external tools, no sockets. The inner loop (<c>./build.ps1 build test</c>) excludes every
/// category; the outer loop and CI run them all. See docs/adr/ADR-0029-test-taxonomy-and-engine-run-modes.md.
/// </summary>
internal static class TestCategory
{
    /// <summary>The xUnit trait name; filter with <c>--filter Category!=Gpu</c>.</summary>
    public const string Name = "Category";

    /// <summary>Creates a D3D12 (including WARP) or Vulkan device.</summary>
    public const string Gpu = "Gpu";

    /// <summary>Runs ffmpeg or ffprobe from PATH.</summary>
    public const string Media = "Media";

    /// <summary>Opens operating-system sockets, including loopback.</summary>
    public const string Network = "Network";

    /// <summary>Takes several seconds on a developer machine even without the capabilities above.</summary>
    public const string Slow = "Slow";
}
