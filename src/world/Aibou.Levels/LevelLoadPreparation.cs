namespace Aibou.Levels;

/// <summary>
/// Immutable, reusable, world-independent level data prepared by <see cref="LevelLoader"/>.
/// Preparation performs provider I/O, validation and streaming dependency resolution;
/// committing it is the operation that mutates an <see cref="Aibou.World.EntityWorld"/>.
/// </summary>
public sealed class LevelLoadPreparation
{
    internal LevelLoader Owner { get; }
    internal int ConfigurationVersion { get; }
    internal LevelDocument Document { get; }
    internal string? Uri { get; }
    internal List<(int FeatureIndex, int EntityIndex, Action<Aibou.World.Entity> Apply)> Mutations { get; } = [];

    internal LevelLoadPreparation(LevelLoader owner, int configurationVersion, LevelDocument document, string? uri)
    {
        Owner = owner;
        ConfigurationVersion = configurationVersion;
        Document = document;
        Uri = uri;
    }
}
