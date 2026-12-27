using Aibou.Core.Hosting;

namespace Aibou.Rendering;

internal sealed class RendererRunCheck(
    RendererSubsystem renderer) : IAibouRunCheck
{
    public string Name => "Aibou.Rendering";

    public AibouRunCheckResult Verify()
    {
        renderer.RhiDevice.WaitIdle();
        int byteCount = checked((int)((long)renderer.Options.Width * renderer.Options.Height * 4));
        byte[] pixels = new byte[byteCount];
        if (!renderer.RhiDevice.TryReadbackTexture2D(
                renderer.RhiDevice.GetBackBufferTexture(),
                pixels,
                out _,
                out _))
        {
            return new AibouRunCheckResult(false, "back-buffer readback failed");
        }

        string firstPixel = Convert.ToHexString(pixels.AsSpan(0, 4));
        if (renderer.DrawsDroppedLastFrame > 0)
        {
            return new AibouRunCheckResult(
                false,
                $"renderer dropped {renderer.DrawsDroppedLastFrame} draw(s) in the final frame",
                firstPixel);
        }

        return new AibouRunCheckResult(true, "back-buffer readback succeeded", firstPixel);
    }
}
