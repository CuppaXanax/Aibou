using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.World;
using Aibou.World.Components;

namespace Aibou.Levels;

/// <summary>
/// Hydrates <see cref="LevelEntityDesc.Model"/> URIs by loading them through <see cref="IContentManager"/> and attaching <see cref="RenderModelData"/>.
/// </summary>
public sealed class ModelFeature : IStreamingLevelResourceFeature
{
    /// <inheritdoc />
    public int Order => 100;

    /// <inheritdoc />
    public bool Handles(LevelEntityDesc desc) => !string.IsNullOrEmpty(desc.Model);

    /// <inheritdoc />
    public async ValueTask ApplyAsync(Entity entity, LevelEntityDesc desc, LevelLoadContext context, CancellationToken cancellationToken)
    {
        LevelFeatureMutation mutation = await PrepareWithOwnershipAsync(desc, context.ContentManager, cancellationToken).ConfigureAwait(false);
        Action? release = mutation.Apply(entity);
        if (release is not null)
        {
            try
            {
                context.RegisterResourceRelease(release);
            }
            catch
            {
                release();
                throw;
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask<LevelFeatureMutation> PrepareWithOwnershipAsync(
        LevelEntityDesc desc,
        IContentManager? content,
        CancellationToken cancellationToken)
    {
        string? modelUri = desc.Model;
        if (string.IsNullOrEmpty(modelUri))
        {
            return new LevelFeatureMutation(static _ => null);
        }

        if (content is null)
        {
            throw new InvalidOperationException($"Entity '{desc.Id}' specifies model '{modelUri}', but no IContentManager was provided to LevelLoader.");
        }

        AssetHandle<AibouModel> handle = await content.LoadModelAsync(modelUri, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return new LevelFeatureMutation(entity =>
        {
            if (!content.Retain(handle))
            {
                throw new InvalidOperationException($"Model asset '{modelUri}' was evicted before entity '{desc.Id}' could commit.");
            }

            try
            {
                entity.Set(RenderModelData.Create(handle));
                return () =>
                {
                    if (!content.Release(handle))
                    {
                        throw new InvalidOperationException($"Model asset '{modelUri}' lost its retained ownership before entity '{desc.Id}' retired.");
                    }
                };
            }
            catch
            {
                content.Release(handle);
                throw;
            }
        });
    }
}
