using Aibou.Content;
using Aibou.World;

namespace Aibou.Levels;

/// <summary>
/// Provides shared services and metadata to <see cref="ILevelEntityFeature"/> implementations during a level load operation.
/// </summary>
public sealed class LevelLoadContext
{
    private readonly Action<Action>? _registerResourceRelease;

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
        : this(world, contentManager, uri, null)
    {
    }

    internal LevelLoadContext(
        EntityWorld world,
        IContentManager? contentManager,
        string? uri,
        Action<Action>? registerResourceRelease)
    {
        World = world ?? throw new ArgumentNullException(nameof(world));
        ContentManager = contentManager;
        Uri = uri;
        _registerResourceRelease = registerResourceRelease;
    }

    /// <summary>
    /// Transfers a resource release action to the committed <see cref="LevelInstance"/>.
    /// </summary>
    /// <param name="release">The action that releases one acquired resource ownership pin.</param>
    /// <exception cref="InvalidOperationException">The context was not created for an active level commit.</exception>
    public void RegisterResourceRelease(Action release)
    {
        ArgumentNullException.ThrowIfNull(release);
        if (_registerResourceRelease is null)
        {
            throw new InvalidOperationException("Resource releases can only be registered during a level commit.");
        }

        _registerResourceRelease(release);
    }
}
