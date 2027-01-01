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
    private readonly SemaphoreSlim _slots = new(Math.Max(1, Environment.ProcessorCount - 2));
    private readonly List<(string SourceHash, Task Check)> _checks = [];
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private string? _passedPath;
    private volatile bool _failed;

    public WgslSemanticShaderCompiler(string? nagaExecutable = null)
    {
        _nagaExecutable = string.IsNullOrWhiteSpace(nagaExecutable)
            ? Environment.GetEnvironmentVariable(NagaExecutableEnvironmentVariable) ?? "naga"
            : nagaExecutable;
    }

    /// <summary>Encodes the shader and starts checking it. Call <see cref="CompleteValidation"/> before using the results.</summary>
    public ShaderCompileResult Compile(ShaderCompileRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_checks.Count == 0 && _passedPath is null)
        {
            LoadPassed();
        }

        string sourceHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(request.Source)));
        if (_seen.Add(sourceHash))
        {
            // Waiting here also limits how many sources are held in memory.
            _slots.Wait();
            _checks.Add((sourceHash, Task.Factory.StartNew(
                () =>
                {
                    try
                    {
                        ValidateWithNaga(request);
                    }
                    catch
                    {
                        _failed = true;
                        throw;
                    }
                    finally
                    {
                        _slots.Release();
                    }
                },
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default)));
        }

        if (_failed)
        {
            CompleteValidation();
        }

        return _encoder.Compile(request);
    }

    /// <summary>Waits for every check, remembers the shaders that passed, and throws the first failure in request order.</summary>
    public void CompleteValidation()
    {
        Task.WhenAll(_checks.Select(static item => item.Check))
            .ContinueWith(static _ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default)
            .Wait();
        SavePassed(_checks.Where(static item => item.Check.IsCompletedSuccessfully).Select(static item => item.SourceHash));
        Task? failed = _checks.Select(static item => item.Check).FirstOrDefault(static check => check.IsFaulted);
        _checks.Clear();
        failed?.GetAwaiter().GetResult();
    }

    // The file name covers the validator and its arguments, so a different Naga checks everything again.
    private void LoadPassed()
    {
        _passedPath = string.Empty;
        string identity = GetToolIdentity();
        if (identity.StartsWith("missing:", StringComparison.Ordinal))
        {
            return;
        }

        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("1:" + identity)))[..16];
        _passedPath = Path.Combine(Path.GetTempPath(), "aibou-shader-cook-cache", "wgsl", $"naga-{key}.txt");
        try
        {
            if (File.Exists(_passedPath))
            {
                _seen.UnionWith(File.ReadLines(_passedPath).Where(static line => line.Length == SHA256.HashSizeInBytes * 2));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Only costs time: the shaders are checked again.
        }
    }

    private void SavePassed(IEnumerable<string> sourceHashes)
    {
        string[] lines = [.. sourceHashes];
        if (lines.Length == 0 || string.IsNullOrEmpty(_passedPath))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_passedPath)!);
            File.AppendAllLines(_passedPath, lines);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Another cook may be writing. Only costs time.
        }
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

    private void ValidateWithNaga(ShaderCompileRequest request)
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
            if (process.ExitCode != 0)
            {
                string diagnostic = stderr.Result.Trim();
                if (diagnostic.Length == 0)
                {
                    diagnostic = stdout.Result.Trim();
                }
                throw new InvalidDataException(
                    $"Naga semantic validation failed for WGSL shader '{request.Name}' ({request.EntryPoint}): {diagnostic}");
            }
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
