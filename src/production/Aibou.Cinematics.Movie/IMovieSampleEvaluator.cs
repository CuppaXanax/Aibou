namespace Aibou.Cinematics.Movie;

/// <summary>Produces one linear, straight-alpha RGBA image sample synchronously or asynchronously. Calls are sequential and the supplied memory must not be retained after completion.</summary>
public interface IMovieSampleEvaluator
{
    /// <summary>Gets the exact camera and render-pass names this evaluator supports.</summary>
    MovieEvaluatorCapabilities Capabilities => MovieEvaluatorCapabilities.Default;

    /// <summary>Fills exactly width*height*4 floats in row-major RGBA order.</summary>
    ValueTask EvaluateAsync(MovieSampleContext context, int width, int height, Memory<float> linearRgba, CancellationToken cancellationToken);
}
