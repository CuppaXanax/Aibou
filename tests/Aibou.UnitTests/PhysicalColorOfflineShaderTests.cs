using System.Diagnostics;
using System.Text;
using Aibou.Rendering.Shaders.BuiltIn;
using Aibou.RHI;
using Aibou.RHI.D3D12;
using Aibou.RHI.Vulkan;
using Aibou.RHI.WebGpu;
using Aibou.Shaders;
using Xunit;

namespace Aibou.UnitTests;

public sealed class PhysicalColorOfflineShaderTests
{
    [Fact]
    public void PostProcessColorShader_CompilesHlslOfflineWithDxc()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            throw Xunit.Sdk.SkipException.ForSkip("Offline DXC compilation requires Windows 10 or later.");
        }

        GeneratedShaderModule module = PostProcessShader.Module;
        string hlsl = module.GetArtifact(ShaderLanguage.Hlsl)!.Source;
        string cacheDirectory = Path.Combine(AppContext.BaseDirectory, "physical-color-offline-dxc-cache");

        DxcShaderCompiler dxc;
        try
        {
            dxc = new DxcShaderCompiler(cacheDirectory: cacheDirectory);
        }
        catch (FileNotFoundException exception)
        {
            throw Xunit.Sdk.SkipException.ForSkip(exception.Message);
        }

        try
        {
            Assert.NotEmpty(dxc.Compile(new ShaderCompileRequest(
                "PhysicalPostVS", hlsl, "PostVS", ShaderStage.Vertex, TargetProfile: "6_6")).Bytecode);
            Assert.NotEmpty(dxc.Compile(new ShaderCompileRequest(
                "PhysicalPostPS", hlsl, "PostPS", ShaderStage.Pixel, TargetProfile: "6_6")).Bytecode);
        }
        finally
        {
            if (Directory.Exists(cacheDirectory))
            {
                Directory.Delete(cacheDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public void PostProcessColorShader_ValidatesWgslOfflineWithNaga()
    {
        string naga = ResolveNagaPath();
        if (naga.Length == 0)
        {
            throw Xunit.Sdk.SkipException.ForSkip("Naga was not found; install naga-cli or set AIBOU_NAGA_EXECUTABLE.");
        }

        string wgsl = PostProcessShader.Module.GetArtifact(ShaderLanguage.Wgsl)!.Source;
        byte[] precompiled = new PrecompiledWgslShaderCompiler().Compile(
            new ShaderCompileRequest("PhysicalPostWGSL", wgsl, "PostPS", ShaderStage.Pixel)).Bytecode;

        Assert.Equal(wgsl, Encoding.UTF8.GetString(precompiled));
        ValidateWithNaga(naga, wgsl);
    }

    [Fact]
    public void PostProcessColorShader_CompilesSpirvOfflineWithDxc()
    {
        string cacheDirectory = Path.Combine(AppContext.BaseDirectory, "physical-color-offline-spirv-cache");
        SpirvDxcShaderCompiler compiler;
        try
        {
            compiler = new SpirvDxcShaderCompiler(cacheDirectory: cacheDirectory);
        }
        catch (Exception exception) when (exception is FileNotFoundException or System.ComponentModel.Win32Exception)
        {
            throw Xunit.Sdk.SkipException.ForSkip(exception.Message);
        }

        try
        {
            string hlsl = PostProcessShader.Module.GetArtifact(ShaderLanguage.Hlsl)!.Source;
            byte[] vertex = compiler.Compile(new ShaderCompileRequest(
                "PhysicalPostVSSpirv", hlsl, "PostVS", ShaderStage.Vertex, TargetProfile: "6_6")).Bytecode;
            byte[] pixel = compiler.Compile(new ShaderCompileRequest(
                "PhysicalPostPSSpirv", hlsl, "PostPS", ShaderStage.Pixel, TargetProfile: "6_6")).Bytecode;

            Assert.Equal(0x07230203u, BitConverter.ToUInt32(vertex));
            Assert.Equal(0x07230203u, BitConverter.ToUInt32(pixel));
        }
        finally
        {
            if (Directory.Exists(cacheDirectory))
            {
                Directory.Delete(cacheDirectory, recursive: true);
            }
        }
    }

    private static string ResolveNagaPath()
    {
        string? explicitPath = Environment.GetEnvironmentVariable("AIBOU_NAGA_EXECUTABLE");
        if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath))
        {
            return Path.GetFullPath(explicitPath);
        }

        string name = OperatingSystem.IsWindows() ? "naga.exe" : "naga";
        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = Path.Combine(directory.Trim('"'), name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        return string.Empty;
    }

    private static void ValidateWithNaga(string nagaPath, string wgsl)
    {
        var startInfo = new ProcessStartInfo(nagaPath)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("--stdin-file-path");
        startInfo.ArgumentList.Add("physical-color-post.wgsl");

        using Process process = Process.Start(startInfo) ??
            throw new InvalidOperationException("Naga could not be started.");
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        process.StandardInput.Write(wgsl);
        process.StandardInput.Close();
        process.WaitForExit();
        string output = stdoutTask.GetAwaiter().GetResult();
        string error = stderrTask.GetAwaiter().GetResult();
        Assert.True(process.ExitCode == 0, $"Naga rejected generated WGSL. {output}{Environment.NewLine}{error}");
    }
}
