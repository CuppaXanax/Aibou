using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Aibou.Rendering;

/// <summary>
/// Optional adapter to the official OpenColorIO <c>ociobakelut</c> command-line tool.
/// This bakes a named config/input-space/display/view transform to a Resolve .cube file;
/// set <c>AIBOU_OCIO_BAKELUT_PATH</c> or pass an executable path to enable it. It does not
/// parse configs or run OCIO processors in the renderer.
/// </summary>
public static class OcioToolAdapter
{
    private const string ExecutablePathVariable = "AIBOU_OCIO_BAKELUT_PATH";

    /// <summary>Bakes a configured OCIO display/view to a caller-selected .cube output path.</summary>
    public static OcioBakeResult BakeDisplayView(
        string configPath,
        string inputColorSpace,
        string display,
        string view,
        string outputPath,
        int cubeSize = 32,
        string? executablePath = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(inputColorSpace);
        ArgumentException.ThrowIfNullOrWhiteSpace(display);
        ArgumentException.ThrowIfNullOrWhiteSpace(view);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        if (cubeSize is < 2 or > 65)
        {
            throw new ArgumentOutOfRangeException(nameof(cubeSize), "The cube edge must be in [2, 65].");
        }

        string config = Path.GetFullPath(configPath);
        string output = Path.GetFullPath(outputPath);
        if (!File.Exists(config) || !string.Equals(Path.GetExtension(output), ".cube", StringComparison.OrdinalIgnoreCase) ||
            !Directory.Exists(Path.GetDirectoryName(output)))
        {
            return CreateResult(OcioToolStatus.InvalidInput, output, null,
                error: "The OCIO config must exist, and the output must be a .cube path in an existing directory.");
        }

        string? executable = ResolveExecutable(executablePath);
        if (executable is null)
        {
            return CreateResult(OcioToolStatus.MissingDependency, output, null,
                error: "OpenColorIO's optional ociobakelut executable was not found. Install OCIO tools or pass executablePath.");
        }

        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("--iconfig");
        startInfo.ArgumentList.Add(config);
        startInfo.ArgumentList.Add("--inputspace");
        startInfo.ArgumentList.Add(inputColorSpace);
        startInfo.ArgumentList.Add("--displayview");
        startInfo.ArgumentList.Add(display);
        startInfo.ArgumentList.Add(view);
        startInfo.ArgumentList.Add("--format");
        startInfo.ArgumentList.Add("resolve_cube");
        startInfo.ArgumentList.Add("--cubesize");
        startInfo.ArgumentList.Add(cubeSize.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add("--shapersize");
        startInfo.ArgumentList.Add(cubeSize.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add(output);

        try
        {
            using Process process = Process.Start(startInfo) ??
                throw new InvalidOperationException("The OCIO LUT baker process could not be started.");
            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            string stdout = stdoutTask.GetAwaiter().GetResult();
            string stderr = stderrTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
            {
                return new OcioBakeResult(OcioToolStatus.Failed, output, process.ExitCode, stdout, stderr);
            }

            try
            {
                using var reader = File.OpenText(output);
                _ = OcioCubeLut.Parse(reader);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException)
            {
                return new OcioBakeResult(OcioToolStatus.Failed, output, process.ExitCode, stdout,
                    string.Join(Environment.NewLine, stderr, exception.Message));
            }

            return new OcioBakeResult(OcioToolStatus.Succeeded, output, process.ExitCode, stdout, stderr);
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            return CreateResult(OcioToolStatus.MissingDependency, output, null, error: exception.Message);
        }
        catch (IOException exception)
        {
            return CreateResult(OcioToolStatus.Failed, output, null, error: exception.Message);
        }
    }

    private static string? ResolveExecutable(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            return File.Exists(explicitPath) ? Path.GetFullPath(explicitPath) : null;
        }

        string? configuredPath = Environment.GetEnvironmentVariable(ExecutablePathVariable);
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            return File.Exists(configuredPath) ? Path.GetFullPath(configuredPath) : null;
        }

        return OperatingSystem.IsWindows() ? "ociobakelut.exe" : "ociobakelut";
    }

    private static OcioBakeResult CreateResult(OcioToolStatus status, string? output, int? exitCode, string error) =>
        new(status, output, exitCode, string.Empty, error);
}
