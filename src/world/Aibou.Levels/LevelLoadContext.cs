using Aibou.Content;
using Aibou.World;

namespace Aibou.Levels;

/// <summary>
/// Provides shared services and metadata to <see cref="ILevelEntityFeature"/> implementations during a level load operation.
/// </summary>
public sealed class LevelLoadContext
{
    /// <summary>
    /// Gets the optional <see cref="IContentManager"/> supplied to <see cref="LevelLoader"/>.
    /// </summary>
    public IContentManager? ContentManager { get; }

    /// <summary>
    /// Gets the target <see cref="EntityWorld"/> being populated.
    /// </summary>
    public EntityWorld World { get; }

    /// <summary>
    /// Gets the source URI of the level document being loaded, or <see langword="null"/> when loaded from memory or raw bytes.
    /// </summary>
    public string? Uri { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="LevelLoadContext"/> class.
    /// </summary>
    public LevelLoadContext(EntityWorld world, IContentManager? contentManager, string? uri)
    {
        World = world ?? throw new ArgumentNullException(nameof(world));
        ContentManager = contentManager;
        Uri = uri;
    }
}
