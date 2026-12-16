using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.World;
using Aibou.World.Components;

namespace Aibou.Levels;

/// <summary>
/// Hydrates <see cref="LevelEntityDesc.Model"/> URIs by loading them through <see cref="IContentManager"/> and attaching <see cref="RenderModelData"/>.
/// </summary>
public sealed class ModelFeature : IStreamingLevelFeature
{
    /// <inheritdoc />
    public int Order => 100;

    /// <inheritdoc />
    public bool Handles(LevelEntityDesc desc) => !string.IsNullOrEmpty(desc.Model);

    /// <inheritdoc />
    public async ValueTask ApplyAsync(Entity entity, LevelEntityDesc desc, LevelLoadContext context, CancellationToken cancellationToken)
    {
        var apply = await PrepareAsync(desc, context.ContentManager, cancellationToken).ConfigureAwait(false);
        apply(entity);
    }

    /// <inheritdoc />
    public async ValueTask<Action<Entity>> PrepareAsync(LevelEntityDesc desc, IContentManager? content, CancellationToken cancellationToken)
    {
        string? modelUri = desc.Model;
        if (string.IsNullOrEmpty(modelUri)) return static _ => { };

        if (content is null)
            throw new InvalidOperationException($"Entity '{desc.Id}' specifies model '{modelUri}', but no IContentManager was provided to LevelLoader.");

        AssetHandle<AibouModel> handle = await content.LoadModelAsync(modelUri, cancellationToken).ConfigureAwait(false);
        return entity => entity.Set(RenderModelData.Create(handle));
    }
}
