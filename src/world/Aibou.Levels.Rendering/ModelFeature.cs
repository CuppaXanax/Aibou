using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.World;
using Aibou.World.Components;

namespace Aibou.Levels;

/// <summary>
/// Hydrates <see cref="LevelEntityDesc.Model"/> URIs by loading them through <see cref="IContentManager"/> and attaching <see cref="RenderModelData"/>.
/// </summary>
public sealed class ModelFeature : ILevelEntityFeature
{
    /// <inheritdoc />
    public int Order => 100;

    /// <inheritdoc />
    public bool Handles(LevelEntityDesc desc) => !string.IsNullOrEmpty(desc.Model);

    /// <inheritdoc />
    public async ValueTask ApplyAsync(Entity entity, LevelEntityDesc desc, LevelLoadContext context, CancellationToken cancellationToken)
    {
        string? modelUri = desc.Model;
        if (string.IsNullOrEmpty(modelUri)) return;

        if (context.ContentManager is null)
            throw new InvalidOperationException($"Entity '{desc.Id}' specifies model '{modelUri}', but no IContentManager was provided to LevelLoader.");

        AssetHandle<AibouModel> handle = await context.ContentManager.LoadModelAsync(modelUri, cancellationToken).ConfigureAwait(false);
        entity.Set(RenderModelData.Create(handle));
    }
}
