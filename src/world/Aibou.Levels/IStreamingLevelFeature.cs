using Aibou.Content;
using Aibou.World;

namespace Aibou.Levels;

/// <summary>Prepares streaming dependencies without accessing the world. The returned action runs synchronously at the commit boundary.</summary>
public interface IStreamingLevelFeature : ILevelEntityFeature
{
    /// <summary>Loads immutable inputs and returns the mutation to apply to the newly spawned entity.</summary>
    ValueTask<Action<Entity>> PrepareAsync(LevelEntityDesc desc, IContentManager? content, CancellationToken cancellationToken);
}
