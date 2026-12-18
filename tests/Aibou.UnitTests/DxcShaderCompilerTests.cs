using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Aibou.Rhi.D3D12;
using Xunit;

namespace Aibou.UnitTests;

[SupportedOSPlatform("windows10.0")]
public sealed class DxcShaderCompilerTests
{
    [Fact]
    public void ResolveDxcPath_PrefersPackagedArchitectureCompilerToDevelopmentOverride()
    {
        string root = CreateTestDirectory();
        try
        {
            string packaged = Path.Combine(root, "dxc", "x64", "dxc.exe");
            string development = Path.Combine(root, "developer-dxc.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(packaged)!);
            File.WriteAllText(packaged, "");
            File.WriteAllText(development, "");

            string resolved = DxcShaderCompiler.ResolveDxcPath(root, Architecture.X64, development, null, [], true);

            Assert.Equal(packaged, resolved);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ResolveDxcPath_UsesOnlyAnExplicitExistingDevelopmentOverride()
    {
        string root = CreateTestDirectory();
        try
        {
            string development = Path.Combine(root, "developer-dxc.exe");
            File.WriteAllText(development, "");

            string resolved = DxcShaderCompiler.ResolveDxcPath(root, Architecture.Arm64, development, null, [], true);

            Assert.Equal(development, resolved);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ResolveDxcPath_UsesVulkanSdkFallbackForEngineDevelopment()
    {
        string root = CreateTestDirectory();
        try
        {
            string sdkBin = Path.Combine(root, "sdk", "Bin");
            string compiler = Path.Combine(sdkBin, "dxc.exe");
            Directory.CreateDirectory(sdkBin);
            File.WriteAllText(compiler, "");

            string resolved = DxcShaderCompiler.ResolveDxcPath(root, Architecture.X64, null, Path.Combine(root, "sdk"), [], true);

            Assert.Equal(compiler, resolved);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ResolveDxcPath_UsesPathFallbackForEngineDevelopment()
    {
        string root = CreateTestDirectory();
        try
        {
            string pathDirectory = Path.Combine(root, "path");
            string compiler = Path.Combine(pathDirectory, "dxc.exe");
            Directory.CreateDirectory(pathDirectory);
            File.WriteAllText(compiler, "");

            string resolved = DxcShaderCompiler.ResolveDxcPath(root, Architecture.X64, null, null, [pathDirectory], true);

            Assert.Equal(compiler, resolved);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ResolveDxcPath_ReportsAllSupportedLocationsWhenCompilerIsMissing()
    {
        string root = CreateTestDirectory();
        try
        {
            FileNotFoundException exception = Assert.Throws<FileNotFoundException>(
                () => DxcShaderCompiler.ResolveDxcPath(root, Architecture.X64, null, null, [], false));

            Assert.Contains(Path.Combine(root, "dxc", "x64", "dxc.exe"), exception.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("AIBOU_DXC_PATH", exception.Message, StringComparison.Ordinal);
            Assert.Contains("VULKAN_SDK", exception.Message, StringComparison.Ordinal);
            Assert.Contains("PATH", exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string CreateTestDirectory()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "DxcShaderCompilerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }
}
