using Aibou.Rendering.Passes;
using Aibou.Rendering.Sprites;
using Aibou.RHI;

namespace Aibou.Rendering;

/// <summary>Registers the sprite batch pass and its shader requirements as an optional renderer feature.</summary>
public sealed class SpriteRendererFeature : IRendererFeature
{
    /// <summary>Gets the sprite batch used by this feature.</summary>
    public SpriteBatch Batch { get; }

    /// <summary>Creates a sprite renderer feature with a new sprite batch.</summary>
    public SpriteRendererFeature(int maxSprites = SpriteBatch.DefaultMaxSprites)
        : this(new SpriteBatch(maxSprites))
    {
    }

    /// <summary>Creates a sprite renderer feature using the supplied batch.</summary>
    public SpriteRendererFeature(SpriteBatch batch) =>
        Batch = batch ?? throw new ArgumentNullException(nameof(batch));

    /// <inheritdoc />
    public string Name => "Sprites";

    /// <inheritdoc />
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "Pass ownership transfers to the renderer's feature pass recipe.")]
    public void ConfigurePasses(RendererFeaturePassContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.AddPass(new SpriteBatchPass(
            context.Device,
            Batch,
            context.ShaderCompiler,
            context.Renderer.ShaderLibrary?.SourceProvider));
    }

    /// <inheritdoc />
    public void OnBeforeFrame(RendererSubsystem renderer, RenderScene scene, ulong frameIndex)
    {
    }

    /// <inheritdoc />
    public void CollectShaderRequests(RHIShaderTarget target, IList<ShaderCompileRequest> requests)
    {
        ArgumentNullException.ThrowIfNull(requests);
        foreach (ShaderCompileRequest request in SpriteShaderRequests.SpriteBatch(target))
        {
            requests.Add(request);
        }
        requests.Add(SpriteShaderRequests.SpriteBatchUInt(target));
    }

    /// <inheritdoc />
    public void Dispose()
    {
    }
}
