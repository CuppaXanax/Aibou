namespace Aibou.Rendering.Reference;

/// <summary>Selects how a path hit responds to light. Values match the packed GPU material.</summary>
internal enum PathShadingModel : byte
{
    /// <summary>Physically based metal-rough or character response.</summary>
    Physical,

    /// <summary>Banded sunlight with an authored shade color and rim; other lights use the matte response.</summary>
    Toon,

    /// <summary>Authored color is emitted unchanged and receives no light.</summary>
    Unlit
}