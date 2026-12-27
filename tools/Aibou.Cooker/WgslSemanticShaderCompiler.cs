using System.ComponentModel;
using System.Diagnostics;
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

    public WgslSemanticShaderCompiler(string? nagaExecutable = null)
    {
        _nagaExecutable = string.IsNullOrWhiteSpace(nagaExecutable)
            ? Environment.GetEnvironmentVariable(NagaExecutableEnvironmentVariable) ?? "naga"
            : nagaExecutable;
    }

    public ShaderCompileResult Compile(ShaderCompileRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateWithNaga(request);
        return _encoder.Compile(request);
    }

    public string GetToolIdentity()
    {
        string? executablePath = ResolveExecutablePath(_nagaExecutable);
        if (executablePath is null)
        {
            return $"missing:{_nagaExecutable}";
        }

        using FileStream stream = File.OpenRead(executablePath);
        return $"{executablePath}:{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream))}";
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
