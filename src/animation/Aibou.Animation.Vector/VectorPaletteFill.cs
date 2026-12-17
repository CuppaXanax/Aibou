using System.Collections.ObjectModel;
using Aibou.Drawing;

namespace Aibou.Animation.Vector;

/// <summary>Palette assignments for the connected regions in a <see cref="VectorInkRegionMap"/>.</summary>
public sealed class VectorPaletteFill
{
    private readonly DrawingColor[] _palette;
    private readonly int[] _regionPaletteIndices;
    private readonly ReadOnlyCollection<DrawingColor> _paletteView;

    private VectorPaletteFill(VectorInkRegionMap regionMap, DrawingColor[] palette, int[] regionPaletteIndices)
    {
        RegionMap = regionMap;
        _palette = palette;
        _regionPaletteIndices = regionPaletteIndices;
        _paletteView = Array.AsReadOnly(palette);
    }

    /// <summary>Gets the region labels and masks reused by this fill.</summary>
    public VectorInkRegionMap RegionMap { get; }
    /// <summary>Gets a read-only palette of linear-light drawing colors.</summary>
    public IReadOnlyList<DrawingColor> Palette => _paletteView;
    /// <summary>Gets palette indices by region label minus one; -1 leaves that region unfilled.</summary>
    public ReadOnlyMemory<int> RegionPaletteIndices => _regionPaletteIndices;

    /// <summary>
    /// Assigns palette entries to region labels in ascending ID order. Use -1 for regions
    /// such as the exterior that should remain unfilled.
    /// </summary>
    public static VectorPaletteFill Create(VectorInkRegionMap regionMap, ReadOnlySpan<DrawingColor> palette, ReadOnlySpan<int> regionPaletteIndices)
    {
        ArgumentNullException.ThrowIfNull(regionMap);
        if (palette.IsEmpty)
        {
            throw new ArgumentException("At least one palette color is required.", nameof(palette));
        }
        if (regionPaletteIndices.Length != regionMap.Regions.Count)
        {
            throw new ArgumentException($"Expected one palette index for each of the {regionMap.Regions.Count} regions.", nameof(regionPaletteIndices));
        }

        for (int i = 0; i < regionPaletteIndices.Length; i++)
        {
            int paletteIndex = regionPaletteIndices[i];
            if (paletteIndex < -1 || paletteIndex >= palette.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(regionPaletteIndices), $"Region {i + 1} references invalid palette index {paletteIndex}.");
            }
        }

        return new VectorPaletteFill(regionMap, palette.ToArray(), regionPaletteIndices.ToArray());
    }

    /// <summary>Gets the assigned palette index, or -1 when the region is unfilled.</summary>
    public int GetPaletteIndex(int regionId)
    {
        _ = RegionMap.GetRegion(regionId);
        return _regionPaletteIndices[regionId - 1];
    }

    /// <summary>Gets the region's color when it has a palette assignment.</summary>
    public bool TryGetColor(int regionId, out DrawingColor color)
    {
        int paletteIndex = GetPaletteIndex(regionId);
        if (paletteIndex < 0)
        {
            color = default;
            return false;
        }
        color = _palette[paletteIndex];
        return true;
    }

    /// <summary>Writes palette colors per pixel; ink and unassigned regions receive <paramref name="unfilledColor"/>.</summary>
    public void CopyPixels(Span<DrawingColor> destination, DrawingColor unfilledColor = default)
    {
        RegionMap.ValidateDestination(destination);
        ReadOnlySpan<int> labels = RegionMap.Labels.Span;
        for (int i = 0; i < labels.Length; i++)
        {
            int label = labels[i];
            int paletteIndex = label > 0 ? _regionPaletteIndices[label - 1] : -1;
            destination[i] = paletteIndex >= 0 ? _palette[paletteIndex] : unfilledColor;
        }
    }
}
