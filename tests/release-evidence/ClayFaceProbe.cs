#if AIBOU_PACKAGED
using Aibou.Content;
using Aibou.Core.Hosting;
using Aibou.Rhi;

namespace ClayFace;

static partial class Program
{
    static partial void ReportCapture(IAibouHost host, int facePipelines)
    {
        if (host.Services.GetRequiredService<IShaderCompiler>() is not ShaderVariantArchive { IsPackaged: true } archive)
        {
            throw new InvalidOperationException("The release probe must replay a packaged shader archive.");
        }
        using var stream = host.Services.GetRequiredService<IContentProvider>()
            .OpenReadAsync("pak://Shaders/shaders.bin").GetAwaiter().GetResult();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        Console.WriteLine($"ClayFace metrics: {archive.VariantIdentities.Count} variants, {buffer.Length} bytes, {facePipelines} pipelines");
    }
}
#endif
