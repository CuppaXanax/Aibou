using System.Globalization;

namespace Aibou.GameTest.Rendering;

/// <summary>
/// Compares a capture with a committed golden PNG under explicit RMSE and SSIM tolerances (ADR-0033), writing
/// actual, expected, heat-map, and side-by-side artifacts on failure so a reviewer can see what moved.
/// </summary>
public static class GameTestGoldenImage
{
    /// <summary>
    /// The environment variable that, when set to <c>1</c> or <c>true</c>, rewrites goldens from the current render instead
    /// of comparing against them.
    /// </summary>
    public const string UpdateEnvironmentVariable = "AIBOU_UPDATE_GOLDENS";

    /// <summary>Gets whether <see cref="UpdateEnvironmentVariable"/> requests a golden update for this process.</summary>
    public static bool UpdateRequested
    {
        get
        {
            string? value = Environment.GetEnvironmentVariable(UpdateEnvironmentVariable);
            return string.Equals(value, "1", StringComparison.Ordinal) ||
                string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Asserts that <paramref name="actual"/> matches the golden at <paramref name="goldenPath"/>, or rewrites the golden when an
    /// update is requested.
    /// </summary>
    /// <param name="actual">The capture under test.</param>
    /// <param name="goldenPath">The committed golden PNG path.</param>
    /// <param name="artifactDirectory">Where to write failure artifacts named after the golden.</param>
    /// <param name="maxRootMeanSquareError">The largest accepted RMSE in 8-bit units.</param>
    /// <param name="minStructuralSimilarity">The smallest accepted mean SSIM.</param>
    /// <param name="update">Whether to rewrite the golden; null reads <see cref="UpdateRequested"/>.</param>
    /// <returns>The measured difference, or null when the golden was rewritten.</returns>
    /// <exception cref="GameTestFailureException">The golden is missing, has a different size, or exceeds a tolerance.</exception>
    public static GameTestImageDifference? AssertMatches(
        GameTestFrameCapture actual,
        string goldenPath,
        string artifactDirectory,
        double maxRootMeanSquareError,
        double minStructuralSimilarity,
        bool? update = null)
    {
        ArgumentNullException.ThrowIfNull(actual);
        ArgumentException.ThrowIfNullOrWhiteSpace(goldenPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(artifactDirectory);
        ArgumentOutOfRangeException.ThrowIfNegative(maxRootMeanSquareError);

        string name = Path.GetFileNameWithoutExtension(goldenPath);
        string actualPath = Path.Combine(artifactDirectory, name + ".actual.png");
        if (update ?? UpdateRequested)
        {
            actual.SavePng(goldenPath);
            return null;
        }

        if (!File.Exists(goldenPath))
        {
            actual.SavePng(actualPath);
            throw new GameTestFailureException(
                $"Golden '{goldenPath}' does not exist. Review '{actualPath}' and, if it is correct, rerun with " +
                $"{UpdateEnvironmentVariable}=1 to record it.");
        }

        GameTestFrameCapture expected = GameTestFrameCapture.LoadPng(goldenPath);
        if (expected.Width != actual.Width || expected.Height != actual.Height)
        {
            actual.SavePng(actualPath);
            throw new GameTestFailureException(string.Create(CultureInfo.InvariantCulture,
                $"Golden '{goldenPath}' is {expected.Width}x{expected.Height} but the render is {actual.Width}x{actual.Height}; actual written to '{actualPath}'."));
        }

        GameTestImageDifference difference = GameTestImageComparison.Compare(expected, actual);
        if (difference.RootMeanSquareError <= maxRootMeanSquareError &&
            difference.StructuralSimilarity >= minStructuralSimilarity)
        {
            return difference;
        }

        GameTestFrameCapture heatmap = GameTestImageComparison.CreateDifferenceHeatmap(expected, actual);
        string expectedPath = Path.Combine(artifactDirectory, name + ".expected.png");
        string diffPath = Path.Combine(artifactDirectory, name + ".diff.png");
        string sheetPath = Path.Combine(artifactDirectory, name + ".sheet.png");
        actual.SavePng(actualPath);
        expected.SavePng(expectedPath);
        heatmap.SavePng(diffPath);
        GameTestImageComparison.CreateSheet(expected, actual, heatmap).SavePng(sheetPath);
        throw new GameTestFailureException(string.Create(CultureInfo.InvariantCulture,
            $"Render does not match golden '{goldenPath}': {difference} (limits RMSE <= {maxRootMeanSquareError:F3}, SSIM >= {minStructuralSimilarity:F5}). Artifacts: '{sheetPath}' (expected | actual | diff). If the change is intended, rerun with {UpdateEnvironmentVariable}=1."));
    }
}
