using Aibou.World;

namespace Aibou.Levels;

/// <summary>
/// Extends <see cref="LevelLoader"/> with an opt-in entity hydration step such as attaching models or physics colliders.
/// </summary>
public interface ILevelEntityFeature
{
    /// <summary>
    /// Gets the deterministic execution order for this feature. Lower values execute first.
    /// </summary>
    int Order { get; }

    /// <summary>
    /// Returns <see langword="true"/> if this feature handles fields present on <paramref name="desc"/>.
    /// </summary>
    bool Handles(LevelEntityDesc desc);

    /// <summary>
    /// Applies this feature to <paramref name="entity"/> using the descriptor and active load context.
    /// </summary>
    ValueTask ApplyAsync(Entity entity, LevelEntityDesc desc, LevelLoadContext context, CancellationToken cancellationToken);
}
