using Aibou.World;

namespace Aibou.Levels;

/// <summary>
/// Applies a prepared feature mutation and optionally returns its per-entity resource release action.
/// </summary>
public sealed class LevelFeatureMutation
{
    private readonly Func<Entity, Action?> _apply;

    /// <summary>
    /// Initializes a prepared mutation whose release action is transferred to the committed level instance.
    /// </summary>
    /// <param name="apply">Applies the mutation and returns a release action after successful ownership acquisition.</param>
    public LevelFeatureMutation(Func<Entity, Action?> apply)
    {
        ArgumentNullException.ThrowIfNull(apply);
        _apply = apply;
    }

    /// <summary>
    /// Applies this mutation to a newly spawned entity.
    /// </summary>
    /// <param name="entity">The entity being hydrated.</param>
    /// <returns>A release action transferred to the level instance, or <see langword="null"/> when no resource was acquired.</returns>
    public Action? Apply(Entity entity) => _apply(entity);
}
