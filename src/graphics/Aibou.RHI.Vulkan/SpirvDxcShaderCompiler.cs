using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Aibou.RHI.Vulkan;

/// <summary>Compiles HLSL into validated-target SPIR-V using DXC and caches results by source and ABI version.</summary>
public sealed class SpirvDxcShaderCompiler : IShaderCompiler
{
    private readonly string _dxcPath;
    private readonly string _cacheDirectory;
    private readonly string _profile;
    private readonly string _dxcVersion;

    /// <summary>Creates a DXC SPIR-V compiler.</summary>
    /// <param name="dxcPath">Optional DXC executable path. Defaults to VULKAN_SDK and then PATH.</param>
    /// <param name="cacheDirectory">Optional persistent cache directory.</param>
    /// <param name="shaderModel">Shader-model profile suffix such as <c>6_6</c>.</param>
    public SpirvDxcShaderCompiler(string? dxcPath = null, string? cacheDirectory = null, string shaderModel = "6_6")
    {
        _dxcPath = dxcPath ?? ResolveDxcPath();
        _cacheDirectory = cacheDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Aibou",
            "spirv-cache");
        _profile = string.IsNullOrWhiteSpace(shaderModel) ? throw new ArgumentException("A shader model is required.", nameof(shaderModel)) : shaderModel;
        Directory.CreateDirectory(_cacheDirectory);
        _dxcVersion = GetDxcVersion(_dxcPath);
    }

    /// <summary>Compiles the supplied source into Vulkan 1.3 SPIR-V.</summary>
    public ShaderCompileResult Compile(ShaderCompileRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        string target = $"{GetStagePrefix(request.Stage)}_{_profile}";
        string key = ComputeKey(request, target, _dxcVersion);
        string outputPath = Path.Combine(_cacheDirectory, $"{key}.spv");
        if (File.Exists(outputPath))
        {
            byte[] cachedBytecode = File.ReadAllBytes(outputPath);
            if (IsValidSpirv(cachedBytecode))
            {
                return new ShaderCompileResult(cachedBytecode, key, FromCache: true);
            }

            File.Delete(outputPath);
        }

        string uniqueId = Guid.NewGuid().ToString("N");
        string sourcePath = Path.Combine(_cacheDirectory, $"{uniqueId}.hlsl");
        string temporaryOutputPath = Path.Combine(_cacheDirectory, $"{uniqueId}.spv.tmp");
        File.WriteAllText(sourcePath, request.Source, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        try
        {
            ProcessStartInfo startInfo = new(_dxcPath)
            {
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("-spirv");
            startInfo.ArgumentList.Add("-fspv-target-env=vulkan1.3");
            startInfo.ArgumentList.Add("-fvk-use-dx-layout");
            if (request.Stage is ShaderStage.Mesh or ShaderStage.Amplification)
            {
                startInfo.ArgumentList.Add("-fspv-extension=SPV_EXT_mesh_shader");
                startInfo.ArgumentList.Add("-fspv-extension=SPV_EXT_descriptor_indexing");
            }
            if (request.Source.Contains("RayQuery", StringComparison.Ordinal) ||
                request.Source.Contains("RaytracingAccelerationStructure", StringComparison.Ordinal))
            {
                startInfo.ArgumentList.Add("-fspv-extension=SPV_KHR_ray_query");
                startInfo.ArgumentList.Add("-fspv-extension=SPV_EXT_descriptor_indexing");
            }
            startInfo.ArgumentList.Add("-E");
            startInfo.ArgumentList.Add(request.EntryPoint);
            startInfo.ArgumentList.Add("-T");
            startInfo.ArgumentList.Add(target);
            AddBindingArguments(startInfo);
            startInfo.ArgumentList.Add("-fvk-support-nonzero-base-instance");
            if (request.Stage is ShaderStage.Vertex or ShaderStage.Mesh)
            {
                // Keep a positive Vulkan viewport height; a negative height would invert winding on some drivers.
                startInfo.ArgumentList.Add("-fvk-invert-y");
            }

            if (request.Defines is not null)
            {
                foreach ((string name, string value) in request.Defines.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    startInfo.ArgumentList.Add("-D");
                    startInfo.ArgumentList.Add(string.IsNullOrEmpty(value) ? name : $"{name}={value}");
                }
            }

            startInfo.ArgumentList.Add("-Fo");
            startInfo.ArgumentList.Add(temporaryOutputPath);
            startInfo.ArgumentList.Add(sourcePath);
            using Process process = Process.Start(startInfo)
                ?? throw new InvalidOperationException($"Failed to launch DXC executable '{_dxcPath}'.");
            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            string stdout = stdoutTask.GetAwaiter().GetResult();
            string stderr = stderrTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0 || !File.Exists(temporaryOutputPath))
            {
                throw new InvalidOperationException(
                    $"DXC SPIR-V compilation failed for '{request.Name}' ({request.EntryPoint}/{target}):{Environment.NewLine}{stderr}{stdout}");
            }

            byte[] bytecode = File.ReadAllBytes(temporaryOutputPath);
            if (!IsValidSpirv(bytecode))
            {
                throw new InvalidOperationException($"DXC produced invalid SPIR-V bytecode for '{request.Name}'.");
            }

            try
            {
                File.Move(temporaryOutputPath, outputPath, overwrite: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException && File.Exists(outputPath))
            {
                // Another compile of the same shader is publishing or reading the same bytes.
            }

            return new ShaderCompileResult(bytecode, key, FromCache: false);
        }
        finally
        {
            TryDeleteScratchFile(sourcePath);
            TryDeleteScratchFile(temporaryOutputPath);
        }
    }

    private static string ResolveDxcPath()
    {
        string? sdk = Environment.GetEnvironmentVariable(VulkanNative.SdkEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(sdk))
        {
            string executable = OperatingSystem.IsWindows() ? "dxc.exe" : "dxc";
            foreach (string directoryName in new[] { "Bin", "bin" })
            {
                string candidate = Path.Combine(sdk, directoryName, executable);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return OperatingSystem.IsWindows() ? "dxc.exe" : "dxc";
    }

    private static void AddBindingArguments(ProcessStartInfo startInfo)
    {
        for (uint index = 0; index < VulkanBindingAbi.ConstantBufferCount; index++)
        {
            AddRegisterBinding(startInfo, $"b{index}", 0, VulkanBindingAbi.GetDescriptorBinding('b', index), VulkanBindingAbi.ExplicitSet);
        }

        for (uint index = 0; index < VulkanBindingAbi.ShaderResourceCount; index++)
        {
            AddRegisterBinding(startInfo, $"t{index}", 0, VulkanBindingAbi.GetDescriptorBinding('t', index), VulkanBindingAbi.ExplicitSet);
        }

        for (uint index = 0; index < VulkanBindingAbi.UnorderedAccessCount; index++)
        {
            AddRegisterBinding(startInfo, $"u{index}", 0, VulkanBindingAbi.GetDescriptorBinding('u', index), VulkanBindingAbi.ExplicitSet);
        }

        for (uint index = 0; index < VulkanBindingAbi.SamplerCount; index++)
        {
            AddRegisterBinding(startInfo, $"s{index}", 0, VulkanBindingAbi.GetDescriptorBinding('s', index), VulkanBindingAbi.ExplicitSet);
        }

        AddRegisterBinding(startInfo, "t0", 1, VulkanBindingAbi.BindlessFloatTextureBinding, VulkanBindingAbi.BindlessSampledImageSet);
        AddRegisterBinding(startInfo, "t0", 3, VulkanBindingAbi.BindlessUintTextureBinding, VulkanBindingAbi.BindlessSampledImageSet);
        for (uint space = 4; space <= 8; space++)
        {
            AddRegisterBinding(startInfo, "t0", space, VulkanBindingAbi.BindlessStructuredBufferBinding, VulkanBindingAbi.BindlessSampledImageSet);
        }

        AddRegisterBinding(
            startInfo,
            "t0",
            9,
            VulkanBindingAbi.BindlessAccelerationStructureBinding,
            VulkanBindingAbi.BindlessSampledImageSet);
        AddRegisterBinding(startInfo, "u0", 2, VulkanBindingAbi.BindlessUavBinding, VulkanBindingAbi.BindlessUavSet);
    }

    private static void AddRegisterBinding(
        ProcessStartInfo startInfo,
        string register,
        uint space,
        uint bindingBase,
        uint set)
    {
        startInfo.ArgumentList.Add("-fvk-bind-register");
        startInfo.ArgumentList.Add(register);
        startInfo.ArgumentList.Add(space.ToString(System.Globalization.CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add(bindingBase.ToString(System.Globalization.CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add(set.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static string GetStagePrefix(ShaderStage stage) => stage switch
    {
        ShaderStage.Vertex => "vs",
        ShaderStage.Pixel => "ps",
        ShaderStage.Compute => "cs",
        ShaderStage.Mesh => "ms",
        ShaderStage.Amplification => "as",
        _ => throw new ArgumentOutOfRangeException(nameof(stage))
    };

    private static string ComputeKey(ShaderCompileRequest request, string target, string dxcVersion)
    {
        StringBuilder builder = new();
        builder.Append(VulkanBindingAbi.Version).Append('|')
            .Append(dxcVersion).Append('|')
            .Append(target).Append('|')
            .Append(request.EntryPoint).Append('|')
            .Append((int)request.Stage).Append('|');
        if (request.Defines is not null)
        {
            foreach ((string name, string value) in request.Defines.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                builder.Append(name).Append('=').Append(value).Append(';');
            }
        }

        builder.Append('|').Append(request.Source);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    private static bool IsValidSpirv(ReadOnlySpan<byte> bytecode) =>
        bytecode.Length >= sizeof(uint) &&
        (bytecode.Length & (sizeof(uint) - 1)) == 0 &&
        BitConverter.ToUInt32(bytecode) == 0x07230203;

    private static string GetDxcVersion(string dxcPath)
    {
        ProcessStartInfo startInfo = new(dxcPath)
        {
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("--version");
        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to query DXC executable '{dxcPath}'.");
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        string stdout = stdoutTask.GetAwaiter().GetResult();
        string stderr = stderrTask.GetAwaiter().GetResult();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"Could not query DXC version:{Environment.NewLine}{stderr}{stdout}");
        }

        return $"{stdout.Trim()}|{stderr.Trim()}";
    }

    private static void TryDeleteScratchFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // A concurrent compiler may still be reading the cache while its unique temporary file is cleaned up.
        }
        catch (UnauthorizedAccessException)
        {
            // Cleanup is best-effort; the atomically published cache entry determines compilation success.
        }
    }
}
