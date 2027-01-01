using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Aibou.RHI.D3D12;

/// <summary>
/// Compiles HLSL shaders to DXIL bytecode using the packaged DirectX Shader Compiler with deterministic permutation hashing and on-disk caching.
/// </summary>
public sealed class DxcShaderCompiler : IShaderCompiler
{
    private const string CompilerPathVariable = "AIBOU_DXC_PATH";
    private const string VulkanSdkVariable = "VULKAN_SDK";
    private const string SearchPathVariable = "PATH";

    private readonly string _dxcPath;
    private readonly string _cacheDir;
    private readonly RHIShaderTarget _defaultTarget;

    /// <summary>Initializes a new instance of <see cref="DxcShaderCompiler"/>.</summary>
    public DxcShaderCompiler(
        string? dxcPath = null,
        string? cacheDirectory = null,
        RHIShaderTarget? defaultTarget = null)
    {
        _dxcPath = dxcPath ?? ResolveDxcPath();
        _cacheDir = cacheDirectory ?? Path.Combine(Path.GetTempPath(), "aibou-shader-cache");
        _defaultTarget = defaultTarget ?? RHIShaderTarget.Hlsl6_6;
        if (!_defaultTarget.IsHlsl)
        {
            throw new ArgumentException("DXC requires an HLSL shader target.", nameof(defaultTarget));
        }

        Directory.CreateDirectory(_cacheDir);
    }

    private static string ResolveDxcPath() =>
        ResolveDxcPath(
            AppContext.BaseDirectory,
            RuntimeInformation.ProcessArchitecture,
            Environment.GetEnvironmentVariable(CompilerPathVariable),
            Environment.GetEnvironmentVariable(VulkanSdkVariable),
            (Environment.GetEnvironmentVariable(SearchPathVariable) ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries),
            IsEngineCheckout());

    internal static string ResolveDxcPath(
        string baseDirectory,
        Architecture architecture,
        string? developmentCompiler,
        string? vulkanSdk,
        IEnumerable<string> searchPath,
        bool allowCheckoutFallback)
    {
        string architectureDirectory = architecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            _ => string.Empty
        };
        if (architectureDirectory.Length != 0)
        {
            string packagedCompiler = Path.Combine(baseDirectory, "dxc", architectureDirectory, "dxc.exe");
            if (File.Exists(packagedCompiler))
            {
                return packagedCompiler;
            }
        }

        if (allowCheckoutFallback &&
            !string.IsNullOrWhiteSpace(developmentCompiler) &&
            File.Exists(developmentCompiler))
        {
            return Path.GetFullPath(developmentCompiler);
        }

        if (allowCheckoutFallback && !string.IsNullOrWhiteSpace(vulkanSdk))
        {
            string sdkCompiler = Path.Combine(vulkanSdk, "Bin", "dxc.exe");
            if (File.Exists(sdkCompiler))
            {
                return sdkCompiler;
            }
        }

        if (allowCheckoutFallback)
        {
            foreach (string directory in searchPath)
            {
                string pathCompiler = Path.Combine(directory, "dxc.exe");
                if (File.Exists(pathCompiler))
                {
                    return pathCompiler;
                }
            }
        }

        string packagedPath = Path.Combine(baseDirectory, "dxc", architectureDirectory, "dxc.exe");
        throw new FileNotFoundException(
            $"Packaged DXC was not found at '{packagedPath}'. Install Aibou.Sdk for development builds; checkout-only fallbacks are AIBOU_DXC_PATH, VULKAN_SDK\\Bin, and PATH.");
    }

    private static bool IsEngineCheckout()
    {
        return HasCheckoutMarker(Environment.CurrentDirectory) ||
               HasCheckoutMarker(AppContext.BaseDirectory);
    }

    private static bool HasCheckoutMarker(string directory)
    {
        DirectoryInfo? current = new(Path.GetFullPath(directory));
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "Aibou.slnx")))
            {
                return true;
            }

            current = current.Parent;
        }

        return false;
    }

    /// <summary>Compiles the supplied source into the requested shader stage.</summary>
    public ShaderCompileResult Compile(ShaderCompileRequest request)
    {
        string profile = request.TargetProfile;
        if (string.IsNullOrWhiteSpace(profile) ||
            (string.Equals(profile, "6_0", StringComparison.Ordinal) &&
             !string.Equals(_defaultTarget.Profile, "6_0", StringComparison.Ordinal)))
        {
            profile = _defaultTarget.Profile;
        }

        bool requiresSm65 = request.Stage is ShaderStage.Mesh or ShaderStage.Amplification
            || (request.Stage is ShaderStage.Compute or ShaderStage.Pixel
                && request.Source.Contains("RayQuery", StringComparison.Ordinal));
        if (requiresSm65 && IsBelowShaderModel65(profile))
        {
            profile = "6_5";
        }
        string target = $"{GetStagePrefix(request.Stage)}_{profile}";

        string key = ComputePermutationKey(request, target);
        string cacheFile = Path.Combine(_cacheDir, $"{key}.dxil");
        if (File.Exists(cacheFile))
        {
            return new ShaderCompileResult(File.ReadAllBytes(cacheFile), key, FromCache: true);
        }

        string uniqueId = Guid.NewGuid().ToString("N");
        string tempSrc = Path.Combine(_cacheDir, $"{uniqueId}.hlsl");
        string tempOutput = Path.Combine(_cacheDir, $"{uniqueId}.dxil.tmp");
        File.WriteAllText(tempSrc, request.Source, Encoding.UTF8);

        var args = new StringBuilder();
        args.Append(System.Globalization.CultureInfo.InvariantCulture, $"-T {target} -E {request.EntryPoint} -Fo \"{tempOutput}\" ");
        if (request.Defines is not null)
        {
            foreach (var kv in request.Defines)
            {
                args.Append(string.IsNullOrEmpty(kv.Value) ? $"-D {kv.Key} " : $"-D {kv.Key}={kv.Value} ");
            }
        }
        args.Append(System.Globalization.CultureInfo.InvariantCulture, $"\"{tempSrc}\"");

        var psi = new ProcessStartInfo
        {
            FileName = _dxcPath,
            Arguments = args.ToString(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        try
        {
            using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to launch DXC at '{_dxcPath}'.");
            Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = proc.StandardError.ReadToEndAsync();
            proc.WaitForExit();
            string stdout = stdoutTask.GetAwaiter().GetResult();
            string stderr = stderrTask.GetAwaiter().GetResult();
            if (proc.ExitCode != 0 || !File.Exists(tempOutput))
            {
                throw new InvalidOperationException($"DXC shader compilation failed for '{request.Name}' ({request.EntryPoint}/{target}):\n{stderr}\n{stdout}");
            }

            byte[] bytecode = File.ReadAllBytes(tempOutput);
            try
            {
                File.Move(tempOutput, cacheFile, overwrite: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException && File.Exists(cacheFile))
            {
                // Another compile of the same shader is publishing or reading the same bytes.
            }

            return new ShaderCompileResult(bytecode, key, FromCache: false);
        }
        finally
        {
            TryDeleteScratchFile(tempSrc);
            TryDeleteScratchFile(tempOutput);
        }
    }

    private static void TryDeleteScratchFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Cleanup is best effort; the compiler result determines success.
        }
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

    private static bool IsBelowShaderModel65(string profile)
    {
        if (string.IsNullOrWhiteSpace(profile))
        {
            return true;
        }

        int sep = profile.IndexOf('_', StringComparison.Ordinal);
        if (sep <= 0 || sep >= profile.Length - 1)
        {
            return true;
        }

        if (!int.TryParse(profile.AsSpan(0, sep), out int major))
        {
            return true;
        }

        if (!int.TryParse(profile.AsSpan(sep + 1), out int minor))
        {
            return true;
        }

        return major < 6 || (major == 6 && minor < 5);
    }

    private static string ComputePermutationKey(ShaderCompileRequest req, string target)
    {
        var sb = new StringBuilder();
        sb.Append(req.EntryPoint).Append('|').Append(target).Append('|');
        if (req.Defines is not null)
        {
            foreach (var kv in req.Defines.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                sb.Append(kv.Key).Append('=').Append(kv.Value).Append(';');
            }
        }
        sb.Append('|').Append(req.Source);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(hash, 0, 8);
    }
}
