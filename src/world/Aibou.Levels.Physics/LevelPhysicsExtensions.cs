namespace Aibou.Levels;

/// <summary>
/// Registers 3D and 2D physics collider hydration features on a <see cref="LevelLoader"/>.
/// </summary>
public static class LevelPhysicsExtensions
{
    /// <summary>
    /// Adds <see cref="Collider3DFeature"/> and <see cref="Collider2DFeature"/> to <paramref name="loader"/>.
    /// </summary>
    public static LevelLoader AddPhysicsFeatures(this LevelLoader loader)
    {
        ArgumentNullException.ThrowIfNull(loader);
        loader.UseFeature(new Collider3DFeature());
        loader.UseFeature(new Collider2DFeature());
        return loader;
    }
}
