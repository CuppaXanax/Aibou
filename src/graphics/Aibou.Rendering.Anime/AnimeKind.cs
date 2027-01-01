namespace Aibou.Rendering.Anime;

/// <summary>Stored in secondary UV.x; secondary UV.y stores openness, vertex alpha controls outline width.</summary>
public enum AnimeKind
{
    /// <summary>Warm skin response.</summary>
    Skin,
    /// <summary>Two-tone fabric.</summary>
    Cloth,
    /// <summary>Hard surface with a specular band.</summary>
    Gear,
    /// <summary>Combed fibres with a highlight band.</summary>
    Hair,
    /// <summary>Flat portrait with drawn features.</summary>
    Face
}
