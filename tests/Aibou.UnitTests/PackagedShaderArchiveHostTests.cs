using System.Text;
using Aibou.Content;
using Aibou.Core.Hosting;
using Aibou.Rendering;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Aibou.RHI.WebGpu;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PackagedShaderArchiveHostTests
{
    [Theory]
    [InlineData("Vulkan", "spirv")]
    [InlineData("WebGPU", "wgsl")]
    public void UsePackagedShaderArchive_SelectsActiveBackendFromContentProvider(string backend, string expectedFormat)
    {
        VerifyArchiveSelection(CreateBuilder(backend), expectedFormat);
    }

    [Fact]
    public void UsePackagedShaderArchive_SelectsDirect3DArchiveOnWindows()
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            VerifyArchiveSelection(AibouHostBuilder.Create().UseD3D12RHI(), "dxil");
        }
    }

    private static void VerifyArchiveSelection(AibouHostBuilder builder, string expectedFormat)
    {
        byte[] archiveBytes = CreateBundle();
        var content = new ArchiveContentProvider(archiveBytes);
        using IAibouHost host = builder
            .AddSingleton<IContentProvider>(content)
            .UsePackagedShaderArchive()
            .Build();

        IShaderCompiler compiler = host.Services.GetRequiredService<IShaderCompiler>();

        Assert.IsType<ShaderVariantArchive>(compiler);
        var archive = (ShaderVariantArchive)compiler;
        Assert.True(archive.IsPackaged);
        Assert.Equal(expectedFormat, archive.Format);
        Assert.Equal("pak://Shaders/shaders.bin", content.LastUri);
    }

    [Fact]
    public void UsePackagedShaderArchive_DoesNotFallbackWhenActiveBackendArchiveIsMissing()
    {
        byte[] archiveBytes = ShaderVariantArchive.Bundle(new Dictionary<string, byte[]>
        {
            ["dxil"] = CreateArchive("dxil"),
            ["wgsl"] = CreateArchive("wgsl")
        });
        using IAibouHost host = AibouHostBuilder.Create()
            .UseVulkanRHI()
            .UsePackagedShaderArchive(archiveBytes)
            .Build();

        InvalidDataException error = Assert.Throws<InvalidDataException>(
            () => host.Services.GetRequiredService<IShaderCompiler>());

        Assert.Contains("no 'spirv' shader archive", error.Message);
    }

    [Fact]
    public void PackagedArchiveCompiler_DoesNotCompileMissingVariants()
    {
        using IAibouHost host = AibouHostBuilder.Create()
            .UseWebGpuRHI(o => o.Bridge = new NullWebGpuBridge())
            .UsePackagedShaderArchive(CreateArchive("wgsl"))
            .Build();
        var archive = Assert.IsType<ShaderVariantArchive>(host.Services.GetRequiredService<IShaderCompiler>());

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
            archive.Compile(new ShaderCompileRequest("not-cooked", "different source", "main", ShaderStage.Vertex)));

        Assert.Contains("coverage failed", error.Message);
    }

    private static byte[] CreateBundle() => ShaderVariantArchive.Bundle(new Dictionary<string, byte[]>
    {
        ["dxil"] = CreateArchive("dxil"),
        ["spirv"] = CreateArchive("spirv"),
        ["wgsl"] = CreateArchive("wgsl")
    });

    private static byte[] CreateArchive(string format)
    {
        ShaderVariantArchive archive = ShaderVariantArchive.Capture(format, new SourceEchoCompiler());
        archive.Compile(new ShaderCompileRequest("cooked", "source", "main", ShaderStage.Vertex));
        return archive.ToArray();
    }

    private static AibouHostBuilder CreateBuilder(string backend) => backend switch
    {
        "Vulkan" => AibouHostBuilder.Create().UseVulkanRHI(),
        "WebGPU" => AibouHostBuilder.Create().UseWebGpuRHI(o => o.Bridge = new NullWebGpuBridge()),
        _ => throw new ArgumentOutOfRangeException(nameof(backend))
    };

    private sealed class SourceEchoCompiler : IShaderCompiler
    {
        public ShaderCompileResult Compile(ShaderCompileRequest request) =>
            new(Encoding.UTF8.GetBytes(request.Source), request.Name, FromCache: false);
    }

    private sealed class ArchiveContentProvider(byte[] archiveBytes) : IContentProvider
    {
        public string Name => "Shader archive test provider";
        public string? LastUri { get; private set; }
        public bool CanHandle(string uri) => uri == "pak://Shaders/shaders.bin";

        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
        {
            LastUri = uri;
            return Task.FromResult<Stream>(new MemoryStream(archiveBytes, writable: false));
        }
    }
}
