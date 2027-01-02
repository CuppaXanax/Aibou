using Aibou.IntegrationTests;
using Aibou.RHI;
using Aibou.RHI.Vulkan;
using Aibou.ShaderToy.Compiler;
using Xunit;

namespace Aibou.ShaderToy.Tests;

public sealed class ShowcaseTests
{
    public static TheoryData<string> Gallery()
    {
        var cases = new TheoryData<string>();
        foreach (var entry in GalleryItem.Load(strict: true))
        {
            cases.Add(entry.Name);
        }
        return cases;
    }

    [Theory]
    [MemberData(nameof(Gallery))]
    [Trait("Category", "Gpu")]
    public void EmbeddedDocumentTranslatesAndProducesAnImage(string name)
    {
        var document = GalleryItem.Load(strict: true).Single(item => item.Name == name).Document;
        var result = ShaderCompilerService.Compile(document.Source);
        Assert.Empty(result.Problems);
        Assert.NotEmpty(result.Wgsl);
        if (!VulkanTestEnvironment.HasVulkanRuntimeAndSpirvDxc)
        {
            throw Xunit.Sdk.SkipException.ForSkip("Rendering requires Vulkan and SPIR-V DXC.");
        }
        var compiler = new SpirvDxcShaderCompiler();
        using var device = new VulkanRHIDevice(new VulkanRHIOptions { EnableValidation = true, ShaderCompiler = compiler });
        using var clock = new Playback(device);
        using var shader = new LiveShader(device, PreparedShader.Prepare(result, compiler, ((IRHIDevice)device).ShaderTarget, default));
        clock.Publish(shader);
        foreach (var parameter in result.Parameters)
        {
            if (document.Values.TryGetValue(parameter.Name, out var values))
            {
                values.CopyTo(shader.Value(parameter));
            }
        }
        clock.Seek(2.4);
        const int side = 160;
        var target = device.CreateTexture(new(side, side, RHIFormat.R8G8B8A8_UNorm,
            RHITextureUsage.RenderTarget | RHITextureUsage.CopySrc | RHITextureUsage.ShaderResource));
        try
        {
            for (int frame = 0; frame < (result.Entries.Length > 2 ? 64 : 1); frame++)
            {
                device.BeginFrame();
                var commands = device.AcquireCommandList();
                clock.Step();
                clock.Draw(commands, target, new(side, side));
                device.Submit(commands);
                device.EndFrame();
            }
            device.WaitIdle();
            var pixels = new byte[side * side * 4];
            Assert.True(device.TryReadbackTexture2D(target, pixels, out _, out _));
            int low = 765, high = 0;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                int level = pixels[i] + pixels[i + 1] + pixels[i + 2];
                high = Math.Max(high, level);
                low = Math.Min(low, level);
            }
            Assert.True(high - low > 20, $"{name} was blank: brightness range {low}–{high}.");
            Assert.Equal(0, device.ValidationErrorCount);
        }
        finally
        {
            device.DestroyTexture(target);
        }
    }
}
