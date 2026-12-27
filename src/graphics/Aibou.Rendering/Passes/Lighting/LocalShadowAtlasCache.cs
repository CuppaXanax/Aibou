using Aibou.RHI;

namespace Aibou.Rendering.Passes;

internal sealed class LocalShadowAtlasCache
{
    private int _signature;
    private bool _isValid;
    private RHITextureHandle _atlasA;
    private RHITextureHandle _atlasB;

    internal bool TryReuse(
        int signature,
        bool eligible,
        RHITextureHandle currentAtlas,
        RHITextureHandle previousAtlas)
    {
        bool sameHistoryPair =
            currentAtlas == _atlasA && previousAtlas == _atlasB ||
            currentAtlas == _atlasB && previousAtlas == _atlasA;
        if (!eligible || !_isValid || _signature != signature || !sameHistoryPair)
        {
            _isValid = false;
            return false;
        }

        return true;
    }

    internal void MarkRendered(
        int signature,
        RHITextureHandle currentAtlas,
        RHITextureHandle previousAtlas)
    {
        _signature = signature;
        _atlasA = currentAtlas;
        _atlasB = previousAtlas;
        _isValid = true;
    }

    internal void Invalidate() => _isValid = false;
}
