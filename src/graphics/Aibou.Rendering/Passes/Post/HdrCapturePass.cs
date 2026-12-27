using Aibou.Rendering.RenderGraph;
using Aibou.RHI;

namespace Aibou.Rendering.Passes;

internal sealed class HdrCapturePass : IRenderPass
{
    private readonly RHITextureHandle[] _textures = new RHITextureHandle[ScreenViewCollection.MaxViews];
    private readonly uint[] _widths = new uint[ScreenViewCollection.MaxViews];
    private readonly uint[] _heights = new uint[ScreenViewCollection.MaxViews];
    private readonly Half[]?[] _readbackBuffers = new Half[]?[ScreenViewCollection.MaxViews];
    private bool _enabled;
    private RenderGraphResourceId _hdrColor;

    public string Name => "HdrCapturePass";
    public RenderPassStage Stage => RenderPassStage.Overlay;
    public int Order => int.MaxValue;

    internal void BeginFrame(bool enabled)
    {
        _enabled = enabled;
        if (enabled)
        {
            Array.Clear(_textures);
            Array.Clear(_widths);
            Array.Clear(_heights);
        }
    }

    internal void EndFrame() => _enabled = false;

    public void Setup(RenderGraphBuilder builder)
    {
        if (!_enabled)
        {
            _hdrColor = RenderGraphResourceId.Invalid;
            return;
        }

        _hdrColor = PostProcessPass.FindHdrColor(builder, includeRetro: true);
        if (!_hdrColor.IsValid)
        {
            throw new NotSupportedException("HDR capture requires a per-view HDR color texture in the render graph.");
        }

        builder.RequireTextureUsage(_hdrColor, RHITextureUsage.CopySrc);
        builder.UseTexture(_hdrColor, RHIResourceState.ShaderResource);
    }

    public void Execute(RenderGraphContext context)
    {
        if (!_enabled)
        {
            return;
        }

        int viewIndex = context.ViewIndex < 0 ? 0 : context.ViewIndex;
        if ((uint)viewIndex >= (uint)_textures.Length)
        {
            throw new NotSupportedException($"HDR capture does not support screen view index {viewIndex}.");
        }

        RHITextureHandle texture = context.GetTexture(_hdrColor);
        if (!texture.IsValid || context.PostWidth == 0 || context.PostHeight == 0)
        {
            throw new NotSupportedException("HDR capture requires a valid, non-empty per-view HDR color texture.");
        }

        _textures[viewIndex] = texture;
        _widths[viewIndex] = context.PostWidth;
        _heights[viewIndex] = context.PostHeight;
    }

    internal bool TryGetCapture(int viewIndex, out RHITextureHandle texture, out uint width, out uint height)
    {
        texture = _textures[viewIndex];
        width = _widths[viewIndex];
        height = _heights[viewIndex];
        return texture.IsValid;
    }

    internal Half[] GetReadbackBuffer(int viewIndex, int elementCount)
    {
        Half[]? buffer = _readbackBuffers[viewIndex];
        if (buffer is null || buffer.Length != elementCount)
        {
            buffer = new Half[elementCount];
            _readbackBuffers[viewIndex] = buffer;
        }

        return buffer;
    }
}
