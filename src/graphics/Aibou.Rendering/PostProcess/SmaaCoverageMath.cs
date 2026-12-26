using System.Numerics;

namespace Aibou.Rendering.PostProcess;

internal static class SmaaCoverageMath
{
    internal const int DefaultSearchLimit = 12;

    internal static SmaaSearchResult SearchLine(
        ReadOnlySpan<byte> primaryEdges,
        ReadOnlySpan<byte> crossingEdges,
        int center,
        int searchLimit = DefaultSearchLimit)
    {
        if (primaryEdges.Length != crossingEdges.Length)
        {
            throw new ArgumentException("Primary and crossing edge fixtures must have equal dimensions.");
        }
        if ((uint)center >= (uint)primaryEdges.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(center));
        }
        ArgumentOutOfRangeException.ThrowIfNegative(searchLimit);
        if (primaryEdges[center] == 0)
        {
            return default;
        }

        float negative = Search(primaryEdges, crossingEdges, center, -1, searchLimit, out float negativeCrossing);
        float positive = Search(primaryEdges, crossingEdges, center, 1, searchLimit, out float positiveCrossing);
        float crossings = negativeCrossing + positiveCrossing;
        float extent = negative + positive + 1f;
        float area = extent / (extent + 2f);
        float balance = (MathF.Min(negative, positive) + 1f) / (MathF.Max(negative, positive) + 1f);
        float coverage = Math.Clamp(area * (0.65f + 0.35f * balance) / (1f + 0.35f * crossings), 0f, 1f);
        return new SmaaSearchResult(negative, positive, crossings, coverage);
    }

    internal static SmaaSearchResult SearchDiagonal(
        ReadOnlySpan<byte> diagonalEdges,
        int center,
        int searchLimit = DefaultSearchLimit)
    {
        if ((uint)center >= (uint)diagonalEdges.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(center));
        }
        ArgumentOutOfRangeException.ThrowIfNegative(searchLimit);
        if (diagonalEdges[center] == 0)
        {
            return default;
        }
        float negative = Search(diagonalEdges, center, -1, searchLimit);
        float positive = Search(diagonalEdges, center, 1, searchLimit);
        float extent = negative + positive + 1f;
        float area = extent / (extent + 2f);
        float balance = (MathF.Min(negative, positive) + 1f) / (MathF.Max(negative, positive) + 1f);
        float coverage = Math.Clamp(area * (0.5f + 0.5f * balance), 0f, 1f);
        return new SmaaSearchResult(negative, positive, 0f, coverage);
    }

    internal static Vector3 ResolveNeighborhood(
        Vector3 center,
        Vector3 leftColor,
        Vector3 rightColor,
        Vector3 topColor,
        Vector3 bottomColor,
        Vector3 diagonal0Color,
        Vector3 diagonal1Color,
        float leftWeight,
        float rightWeight,
        float topWeight,
        float bottomWeight,
        float diagonal0Weight,
        float diagonal1Weight)
    {
        float horizontal = MathF.Max(leftWeight, rightWeight);
        float vertical = MathF.Max(topWeight, bottomWeight);
        float diagonal = MathF.Max(diagonal0Weight, diagonal1Weight);
        if (diagonal > horizontal && diagonal > vertical)
        {
            Vector3 pair = diagonal0Weight >= diagonal1Weight ? diagonal0Color : diagonal1Color;
            return Vector3.Lerp(center, pair, Math.Clamp(diagonal * 0.5f, 0f, 1f));
        }
        if (horizontal >= vertical)
        {
            float total = leftWeight + rightWeight;
            return total <= 0.001f
                ? center
                : (center + leftColor * leftWeight + rightColor * rightWeight) / (1f + total);
        }
        float verticalTotal = topWeight + bottomWeight;
        return verticalTotal <= 0.001f
            ? center
            : (center + topColor * topWeight + bottomColor * bottomWeight) / (1f + verticalTotal);
    }

    private static float Search(
        ReadOnlySpan<byte> primary,
        ReadOnlySpan<byte> crossing,
        int center,
        int direction,
        int limit,
        out float crossings)
    {
        float span = 0f;
        crossings = 0f;
        for (int step = 1; step <= limit; step++)
        {
            int index = center + direction * step;
            if ((uint)index >= (uint)primary.Length || primary[index] == 0)
            {
                break;
            }
            if (crossing[index] != 0)
            {
                crossings = 1f;
                break;
            }
            span += 1f;
        }
        return span;
    }

    private static float Search(ReadOnlySpan<byte> edges, int center, int direction, int limit)
    {
        float span = 0f;
        for (int step = 1; step <= limit; step++)
        {
            int index = center + direction * step;
            if ((uint)index >= (uint)edges.Length || edges[index] == 0)
            {
                break;
            }
            span += 1f;
        }
        return span;
    }
}
