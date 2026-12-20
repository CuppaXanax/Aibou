using System.Globalization;

namespace Aibou.GameTest.Rendering;

/// <summary>
/// Summarizes how far two equally sized captures differ, for golden-image tests and lookdev A/B diagnostics.
/// </summary>
public sealed class GameTestImageDifference
{
    internal GameTestImageDifference(
        double rootMeanSquareError,
        double structuralSimilarity,
        double meanAbsoluteError,
        int maxAbsoluteError,
        int changedPixels,
        int pixelCount)
    {
        RootMeanSquareError = rootMeanSquareError;
        StructuralSimilarity = structuralSimilarity;
        MeanAbsoluteError = meanAbsoluteError;
        MaxAbsoluteError = maxAbsoluteError;
        ChangedPixels = changedPixels;
        PixelCount = pixelCount;
    }

    /// <summary>Gets the root-mean-square RGB error in 8-bit units [0, 255].</summary>
    public double RootMeanSquareError { get; }

    /// <summary>Gets the mean structural similarity of luminance in [-1, 1]; 1 means identical structure.</summary>
    public double StructuralSimilarity { get; }

    /// <summary>Gets the mean absolute RGB error in 8-bit units [0, 255].</summary>
    public double MeanAbsoluteError { get; }

    /// <summary>Gets the largest single-channel absolute error in 8-bit units [0, 255].</summary>
    public int MaxAbsoluteError { get; }

    /// <summary>Gets the number of pixels whose largest channel error exceeds the change threshold.</summary>
    public int ChangedPixels { get; }

    /// <summary>Gets the number of compared pixels.</summary>
    public int PixelCount { get; }

    /// <summary>Gets <see cref="ChangedPixels"/> as a fraction of <see cref="PixelCount"/>.</summary>
    public double ChangedFraction => PixelCount == 0 ? 0d : (double)ChangedPixels / PixelCount;

    /// <summary>Returns the metrics as one invariant-culture line.</summary>
    /// <returns>A human-readable metrics summary.</returns>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture,
        $"RMSE {RootMeanSquareError:F3}, SSIM {StructuralSimilarity:F5}, mean {MeanAbsoluteError:F3}, max {MaxAbsoluteError}, changed {ChangedFraction:P2} ({ChangedPixels}/{PixelCount} px)");
}
