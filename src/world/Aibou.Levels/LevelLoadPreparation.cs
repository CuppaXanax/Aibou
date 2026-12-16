namespace Aibou.Levels;

/// <summary>
/// Immutable, world-independent level data prepared by <see cref="LevelLoader"/>.
/// Preparation performs provider I/O and deserialization; committing it is the
/// operation that mutates an <see cref="Aibou.World.EntityWorld"/>.
/// </summary>
public sealed class LevelLoadPreparation
{
    internal LevelDocument Document { get; }
    internal string? Uri { get; }
    internal List<(int Index, Action<Aibou.World.Entity> Apply)> Mutations { get; } = [];

    internal LevelLoadPreparation(LevelDocument document, string? uri)
    {
        Document = document;
        Uri = uri;
    }
}
