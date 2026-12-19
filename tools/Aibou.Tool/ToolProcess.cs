using System.Diagnostics;

namespace Aibou.Tool;

internal static class ToolProcess
{
    public static async Task<int> RunInteractiveAsync(
        string executable,
        IEnumerable<string> arguments,
        string? workingDirectory = null,
        CancellationToken cancellationToken = default)
    {
        ProcessStartInfo startInfo = CreateStartInfo(executable, arguments, workingDirectory);
        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start '{executable}'.");
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            KillProcessTree(process);
            await process.WaitForExitAsync(CancellationToken.None);
            throw;
        }

        return process.ExitCode;
    }

    public static async Task<ToolProcessResult> RunCaptureWithTimeoutAsync(
        string executable,
        IEnumerable<string> arguments,
        string? workingDirectory,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ProcessStartInfo startInfo = CreateStartInfo(executable, arguments, workingDirectory);
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start '{executable}'.");
        Task<string> outputTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        Task<string> errorTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
        using CancellationTokenSource timeoutSource = new(timeout);
        using CancellationTokenSource linkedSource =
            CancellationTokenSource.CreateLinkedTokenSource(timeoutSource.Token, cancellationToken);
        try
        {
            await process.WaitForExitAsync(linkedSource.Token);
        }
        catch (OperationCanceledException)
        {
            KillProcessTree(process);
            await process.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(outputTask, errorTask);
            if (timeoutSource.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"'{executable}' exceeded the timeout of {timeout}.");
            }

            throw;
        }

        string output = await outputTask;
        string error = await errorTask;
        return new ToolProcessResult(process.ExitCode, output, error);
    }

    public static async Task<ToolProcessOutput> RunStreamingCaptureAsync(
        string executable,
        IEnumerable<string> arguments,
        string? workingDirectory,
        CancellationToken cancellationToken = default)
    {
        ProcessStartInfo startInfo = CreateStartInfo(executable, arguments, workingDirectory);
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start '{executable}'.");
        List<string> lines = [];
        object linesLock = new();
        Task standardOutput = PumpLinesAsync(process.StandardOutput, Console.Out, lines, linesLock);
        Task standardError = PumpLinesAsync(process.StandardError, Console.Error, lines, linesLock);
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            KillProcessTree(process);
            await process.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(standardOutput, standardError);
            throw;
        }

        await Task.WhenAll(standardOutput, standardError);
        return new ToolProcessOutput(process.ExitCode, lines);
    }

    public static async Task RunAsync(
        string executable,
        IEnumerable<string> arguments,
        string? workingDirectory = null,
        CancellationToken cancellationToken = default)
    {
        ProcessStartInfo startInfo = CreateStartInfo(executable, arguments, workingDirectory);
        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start '{executable}'.");
        await process.WaitForExitAsync(cancellationToken);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"'{executable}' failed with exit code {process.ExitCode}.");
        }
    }

    public static async Task<string> CaptureAsync(
        string executable,
        IEnumerable<string> arguments,
        bool throwOnFailure = true,
        CancellationToken cancellationToken = default)
    {
        ProcessStartInfo startInfo = CreateStartInfo(executable, arguments, null);
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;
        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Failed to start '{executable}'.");
        Task<string> outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        string output = await outputTask;
        string error = await errorTask;
        if (throwOnFailure && process.ExitCode != 0)
        {
            throw new InvalidOperationException($"'{executable}' exited with {process.ExitCode}: {error}");
        }

        return output;
    }

    private static ProcessStartInfo CreateStartInfo(
        string executable,
        IEnumerable<string> arguments,
        string? workingDirectory)
    {
        ProcessStartInfo startInfo = new(executable)
        {
            UseShellExecute = false,
            WorkingDirectory = workingDirectory ?? Environment.CurrentDirectory
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    private static void KillProcessTree(Process process)
    {
        if (!process.HasExited)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) when (process.HasExited)
            {
                return;
            }
        }
    }

    private static async Task PumpLinesAsync(
        StreamReader reader,
        TextWriter writer,
        List<string> lines,
        object linesLock)
    {
        while (await reader.ReadLineAsync() is { } line)
        {
            writer.WriteLine(line);
            lock (linesLock)
            {
                lines.Add(line);
            }
        }
    }
}

internal readonly record struct ToolProcessResult(int ExitCode, string StandardOutput, string StandardError);
internal readonly record struct ToolProcessOutput(int ExitCode, IReadOnlyList<string> Lines);
