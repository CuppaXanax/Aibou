using Aibou.Core.Hosting;

namespace Aibou.Rendering;

internal sealed class RendererFrameCapture(RendererSubsystem renderer) : ISessionFrameCapture
{
    public SessionFrameInfo WritePng(Stream destination)
    {
        uint width = renderer.Options.Width;
        uint height = renderer.Options.Height;
        renderer.RHIDevice.WaitIdle();
        byte[] pixels = new byte[checked((int)((long)width * height * 4))];
        if (!renderer.RHIDevice.TryReadbackTexture2D(renderer.RHIDevice.GetBackBufferTexture(), pixels, out _, out _))
        {
            throw new InvalidOperationException("The graphics device could not read back the last frame.");
        }

        PngEncoder.WriteRgba(destination, width, height, pixels, forceOpaqueAlpha: true);
        return new SessionFrameInfo((int)width, (int)height, renderer.DrawsDroppedLastFrame);
    }
}
