using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Aibou.RHI;
using Aibou.RHI.WebGpu;

namespace Aibou.Cooker;

internal sealed class WgslValidatorUnavailableException(string message, Exception? innerException)
    : Exception(message, innerException);

internal sealed class WgslSemanticShaderCompiler : IShaderCompiler
{
    private const string NagaExecutableEnvironmentVariable = "AIBOU_NAGA_EXECUTABLE";
    private const int ValidationTimeoutMilliseconds = 30_000;

    private readonly string _nagaExecutable;
    private readonly PrecompiledWgslShaderCompiler _encoder = new();
    private readonly ConcurrentDictionary<string, Lazy<string?>> _checks = new(StringComparer.Ordinal);
    private readonly Lazy<(string? Path, HashSet<string> Hashes)> _passed;

    public WgslSemanticShaderCompiler(string? nagaExecutable = null)
    {
        _nagaExecutable = string.IsNullOrWhiteSpace(nagaExecutable)
            ? Environment.GetEnvironmentVariable(NagaExecutableEnvironmentVariable) ?? "naga"
            : nagaExecutable;
        _passed = new(LoadPassed);
    }

    /// <summary>Checks and encodes the shader. Safe to call from several threads; each distinct source is checked once.</summary>
    public ShaderCompileResult Compile(ShaderCompileRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        string sourceHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.Source)));
        if (!_passed.Value.Hashes.Contains(sourceHash) &&
            _checks.GetOrAdd(sourceHash, _ => new Lazy<string?>(() => FindErrorWithNaga(request))).Value is { } error)
        {
            throw new InvalidDataException(
                $"Naga semantic validation failed for WGSL shader '{request.Name}' ({request.EntryPoint}): {error}");
        }

        return _encoder.Compile(request);
    }

    /// <summary>Remembers the shaders that passed, so later cooks skip them. Call once all compiles have finished.</summary>
    public void SavePassed()
    {
        string[] lines = [.. _checks
            .Where(static check => check.Value.IsValueCreated && check.Value.Value is null)
            .Select(static check => check.Key)];
        _checks.Clear();
        if (lines.Length == 0 || _passed.Value.Path is not { } path)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllLines(path, lines);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Another cook may be writing. Only costs time.
        }
    }

    // The file name covers the validator and its arguments, so a different Naga checks everything again.
    private (string? Path, HashSet<string> Hashes) LoadPassed()
    {
        var hashes = new HashSet<string>(StringComparer.Ordinal);
        string identity = GetToolIdentity();
        if (identity.StartsWith("missing:", StringComparison.Ordinal))
        {
            return (null, hashes);
        }

        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("1:" + identity)))[..16];
        string path = Path.Combine(Path.GetTempPath(), "aibou-shader-cook-cache", "wgsl", $"naga-{key}.txt");
        try
        {
            if (File.Exists(path))
            {
                hashes.UnionWith(File.ReadLines(path).Where(static line => line.Length == SHA256.HashSizeInBytes * 2));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Only costs time: the shaders are checked again.
        }

        return (path, hashes);
    }
    public string GetToolIdentity()
    {
        string? executablePath = ResolveExecutablePath(_nagaExecutable);
        if (executablePath is null)
        {
            return $"missing:{_nagaExecutable}";
        }

        using FileStream stream = File.OpenRead(executablePath);
        return $"{executablePath}:{Convert.ToHexString(SHA256.HashData(stream))}";
    }

    private string? FindErrorWithNaga(ShaderCompileRequest request)
    {
        var startInfo = new ProcessStartInfo(_nagaExecutable)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("--input-kind");
        startInfo.ArgumentList.Add("wgsl");
        startInfo.ArgumentList.Add("--stdin-file-path");
        startInfo.ArgumentList.Add("shader.wgsl");

        Process process;
        try
        {
            process = Process.Start(startInfo)
                ?? throw MissingValidator();
        }
        catch (Win32Exception exception)
        {
            throw MissingValidator(exception);
        }

        using (process)
        {
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            process.StandardInput.Write(request.Source);
            process.StandardInput.Close();
            if (!process.WaitForExit(ValidationTimeoutMilliseconds))
            {
                process.Kill(entireProcessTree: true);
                throw new InvalidOperationException(
                    $"Naga WGSL validation timed out after {ValidationTimeoutMilliseconds} ms for shader '{request.Name}'.");
            }
            Task.WaitAll(stdout, stderr);
            if (process.ExitCode == 0)
            {
                return null;
            }

            string diagnostic = stderr.Result.Trim();
            return diagnostic.Length == 0 ? stdout.Result.Trim() : diagnostic;
        }
    }

    private WgslValidatorUnavailableException MissingValidator(Exception? inner = null) =>
        new(
            $"WGSL cooking requires the Naga semantic validator. Install Naga and put '{_nagaExecutable}' on PATH, " +
            $"or set {NagaExecutableEnvironmentVariable} / MSBuild property AibouNagaExecutable to its executable path.",
            inner);

    private static string? ResolveExecutablePath(string executable)
    {
        if (Path.IsPathRooted(executable) || executable.Contains(Path.DirectorySeparatorChar) ||
            executable.Contains(Path.AltDirectorySeparatorChar))
        {
            string fullPath = Path.GetFullPath(executable);
            return File.Exists(fullPath) ? fullPath : null;
        }

        string[] extensions = OperatingSystem.IsWindows()
            ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT")
                .Split(';', StringSplitOptions.RemoveEmptyEntries)
            : [string.Empty];
        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string extension in extensions)
            {
                string candidate = Path.Combine(directory, executable + extension);
                if (File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
            }
        }
        return null;
    }
}
