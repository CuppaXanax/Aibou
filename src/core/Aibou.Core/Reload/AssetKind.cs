namespace Aibou.Core.Reload;

/// <summary>
/// Identifies the category of an engine asset participating in hot reload and GPU upload tracking.
/// </summary>
public enum AssetKind : byte
{
    /// <summary>No asset category.</summary>
    None = 0,
    /// <summary>A geometry mesh asset.</summary>
    Mesh = 1,
    /// <summary>A texture asset.</summary>
    Texture = 2,
    /// <summary>A surface material asset.</summary>
    Material = 3,
    /// <summary>A composite model asset.</summary>
    Model = 4,
    /// <summary>A shader program or shader graph asset.</summary>
    Shader = 5,
    /// <summary>An audio asset.</summary>
    Audio = 6,
    /// <summary>A level or scene description asset.</summary>
    Level = 7,
    /// <summary>A hot-reloaded code or script module.</summary>
    Code = 8
}
