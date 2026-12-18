namespace Aibou.Content.Pak;

/// <summary>Maps a level URI to the pak files containing its content and shared dependencies.</summary>
public sealed record PakContentLevel(string LevelUri, string[] PackageFiles);
