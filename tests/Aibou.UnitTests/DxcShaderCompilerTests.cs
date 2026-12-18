using System.Runtime.InteropServices;
using Aibou.Rhi.D3D12;
using Xunit;

namespace Aibou.UnitTests;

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

            string resolved = DxcShaderCompiler.ResolveDxcPath(root, Architecture.X64, development);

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

            string resolved = DxcShaderCompiler.ResolveDxcPath(root, Architecture.Arm64, development);

            Assert.Equal(development, resolved);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ResolveDxcPath_ReportsMissingPackagedCompilerAndDoesNotUsePathLookup()
    {
        string root = CreateTestDirectory();
        try
        {
            FileNotFoundException exception = Assert.Throws<FileNotFoundException>(
                () => DxcShaderCompiler.ResolveDxcPath(root, Architecture.X64, null));

            Assert.Contains(Path.Combine(root, "dxc", "x64", "dxc.exe"), exception.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("AIBOU_DXC_PATH", exception.Message, StringComparison.Ordinal);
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
