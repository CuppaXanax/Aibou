namespace Aibou.Levels;

/// <summary>
/// Registers model hydration features on a <see cref="LevelLoader"/>.
/// </summary>
public static class LevelRenderingExtensions
{
    /// <summary>
    /// Adds <see cref="ModelFeature"/> to <paramref name="loader"/>.
    /// </summary>
    public static LevelLoader AddModelFeature(this LevelLoader loader)
    {
        ArgumentNullException.ThrowIfNull(loader);
        loader.UseFeature(new ModelFeature());
        return loader;
    }
}
