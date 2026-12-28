namespace Aibou.Rendering.Outdoors;

/// <summary>Radial terrain sculpt operation.</summary>
public enum TerrainStampMode
{
    /// <summary>Adds height within the stamp.</summary>
    Raise,
    /// <summary>Subtracts height within the stamp.</summary>
    Lower,
    /// <summary>Blends toward a fixed target elevation.</summary>
    Flatten,
    /// <summary>Blends toward a neighborhood average.</summary>
    Smooth
}
