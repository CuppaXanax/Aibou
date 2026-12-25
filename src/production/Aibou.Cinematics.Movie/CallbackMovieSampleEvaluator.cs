namespace Aibou.Cinematics.Movie;

/// <summary>Adapts a callback returning linear straight-alpha RGBA16F pixels to <see cref="IMovieSampleEvaluator"/>.</summary>
public sealed class CallbackMovieSampleEvaluator : IMovieSampleEvaluator
{
    private readonly MovieSampleRenderer _renderer;

    /// <summary>Creates an evaluator over a callback renderer without taking ownership of renderer resources.</summary>
    public CallbackMovieSampleEvaluator(MovieSampleRenderer renderer, MovieEvaluatorCapabilities? capabilities = null)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        _renderer = renderer;
        Capabilities = capabilities ?? MovieEvaluatorCapabilities.Default;
    }

    /// <inheritdoc />
    public MovieEvaluatorCapabilities Capabilities { get; }

    /// <inheritdoc />
    public async ValueTask EvaluateAsync(MovieSampleContext context, int width, int height, Memory<float> linearRgba, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        int requiredValues = checked(width * height * 4);
        if (linearRgba.Length != requiredValues)
        {
            throw new ArgumentException($"The destination must contain exactly {requiredValues} RGBA values.", nameof(linearRgba));
        }

        ReadOnlyMemory<Half> rendered = await _renderer(context, width, height, cancellationToken);
        if (rendered.Length != requiredValues)
        {
            throw new InvalidOperationException($"The renderer must return exactly {requiredValues} RGBA16F values.");
        }

        CopyToFloat(rendered, linearRgba);
    }

    private static void CopyToFloat(ReadOnlyMemory<Half> source, Memory<float> destination)
    {
        ReadOnlySpan<Half> sourceSpan = source.Span;
        Span<float> destinationSpan = destination.Span;
        for (int i = 0; i < sourceSpan.Length; i++)
        {
            destinationSpan[i] = (float)sourceSpan[i];
        }
    }
}
