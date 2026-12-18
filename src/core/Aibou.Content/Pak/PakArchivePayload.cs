namespace Aibou.Content.Pak;

/// <summary>A cooked payload and its required payload alignment in bytes.</summary>
public readonly record struct PakArchivePayload(string Path, byte[] Data, int Alignment = 16);
