using System.Globalization;

namespace Aibou.Core.Hosting;

/// <summary>Options supplied by the reserved Aibou process arguments.</summary>
public sealed class AibouRunOptions
{
    /// <summary>Gets the application run mode.</summary>
    public AibouRunMode Mode { get; init; }
    /// <summary>Gets the number of frames to render in verify mode.</summary>
    public int Frames { get; init; } = 3;
    /// <summary>Gets whether software graphics adapter selection is requested.</summary>
    public bool SoftwareAdapter { get; init; }
    /// <summary>Gets the expected first RGBA pixel in upper-case hexadecimal.</summary>
    public string? ExpectedFirstPixel { get; init; }
    /// <summary>Gets the optional path for the machine-readable verify result.</summary>
    public string? ResultPath { get; init; }
    /// <summary>Gets the gameplay random seed, or <see langword="null"/> to let the application choose.</summary>
    public int? Seed { get; init; }
    /// <summary>Gets the local pipe name that serves a session.</summary>
    public string? SessionName { get; init; }
    /// <summary>Gets the path that receives a recording of the session's inputs.</summary>
    public string? RecordPath { get; init; }
    /// <summary>Gets the path of a session recording to replay.</summary>
    public string? ReplayPath { get; init; }

    /// <summary>Returns <paramref name="args"/> without reserved <c>--aibou-*</c> options and their values.</summary>
    public static string[] RemoveReservedArguments(ReadOnlySpan<string> args)
    {
        var remaining = new List<string>(args.Length);
        for (int index = 0; index < args.Length; index++)
        {
            string argument = args[index];
            if (argument is null || !argument.StartsWith("--aibou-", StringComparison.Ordinal))
            {
                remaining.Add(argument!);
                continue;
            }

            if (argument is "--aibou-run" or "--aibou-frames" or "--aibou-expect-pixel" or "--aibou-result"
                or "--aibou-session" or "--aibou-seed" or "--aibou-record" or "--aibou-replay")
            {
                index++;
            }
        }

        return [.. remaining];
    }

    /// <summary>Parses and validates reserved Aibou process arguments.</summary>
    /// <exception cref="AibouRunArgumentException">A reserved argument is invalid or used outside the mode it belongs to.</exception>
    public static AibouRunOptions Parse(ReadOnlySpan<string> args)
    {
        AibouRunMode mode = AibouRunMode.Normal;
        int frames = 3;
        bool softwareAdapter = false;
        string? expectedFirstPixel = null;
        string? resultPath = null;
        int? seed = null;
        string? sessionName = null;
        string? recordPath = null;
        string? replayPath = null;
        bool hasRunOption = false;
        bool hasFramesOption = false;
        bool hasSoftwareOption = false;
        bool hasPixelOption = false;
        bool hasResultOption = false;
        bool hasVerifyOnlyOption = false;

        for (int index = 0; index < args.Length; index++)
        {
            string? argument = args[index];
            if (argument is null || !argument.StartsWith("--aibou-", StringComparison.Ordinal))
            {
                continue;
            }

            switch (argument)
            {
                case "--aibou-run":
                    if (hasRunOption)
                    {
                        throw Invalid(argument, "specify --aibou-run only once");
                    }

                    hasRunOption = true;
                    string runMode = RequireValue(args, ref index, argument);
                    mode = runMode switch
                    {
                        "normal" => AibouRunMode.Normal,
                        "verify" => AibouRunMode.Verify,
                        "session" => AibouRunMode.Session,
                        _ => throw Invalid(argument, "use 'normal', 'verify' or 'session'")
                    };
                    break;
                case "--aibou-frames":
                    RejectDuplicate(hasFramesOption, argument);
                    hasFramesOption = true;
                    hasVerifyOnlyOption = true;
                    string frameValue = RequireValue(args, ref index, argument);
                    if (!int.TryParse(frameValue, NumberStyles.None, CultureInfo.InvariantCulture, out frames) ||
                        frames is < 1 or > 10000)
                    {
                        throw Invalid(argument, "use an integer from 1 through 10000");
                    }
                    break;
                case "--aibou-software":
                    RejectDuplicate(hasSoftwareOption, argument);
                    hasSoftwareOption = true;
                    softwareAdapter = true;
                    break;
                case "--aibou-expect-pixel":
                    RejectDuplicate(hasPixelOption, argument);
                    hasPixelOption = true;
                    hasVerifyOnlyOption = true;
                    string pixel = RequireValue(args, ref index, argument);
                    if (pixel.Length != 8 || !IsHex(pixel))
                    {
                        throw Invalid(argument, "supply exactly eight hexadecimal RGBA digits, for example 6495EDFF");
                    }
                    expectedFirstPixel = pixel.ToUpperInvariant();
                    break;
                case "--aibou-result":
                    RejectDuplicate(hasResultOption, argument);
                    hasResultOption = true;
                    hasVerifyOnlyOption = true;
                    resultPath = RequireValue(args, ref index, argument);
                    break;
                case "--aibou-seed":
                    RejectDuplicate(seed is not null, argument);
                    string seedValue = RequireValue(args, ref index, argument);
                    if (!int.TryParse(seedValue, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int parsedSeed))
                    {
                        throw Invalid(argument, "use a 32-bit integer");
                    }
                    seed = parsedSeed;
                    break;
                case "--aibou-session":
                    RejectDuplicate(sessionName is not null, argument);
                    sessionName = RequireValue(args, ref index, argument);
                    break;
                case "--aibou-record":
                    RejectDuplicate(recordPath is not null, argument);
                    recordPath = RequireValue(args, ref index, argument);
                    break;
                case "--aibou-replay":
                    RejectDuplicate(replayPath is not null, argument);
                    replayPath = RequireValue(args, ref index, argument);
                    break;
                default:
                    throw Invalid(argument, "remove it or use a supported --aibou-* option");
            }
        }

        if (hasVerifyOnlyOption && mode != AibouRunMode.Verify)
        {
            throw Invalid("--aibou-run", "add '--aibou-run verify' before verify-only options");
        }

        if (hasSoftwareOption && mode == AibouRunMode.Normal)
        {
            throw Invalid("--aibou-software", "use it with '--aibou-run verify' or '--aibou-run session'");
        }

        if (mode == AibouRunMode.Session)
        {
            if (sessionName is null)
            {
                throw Invalid("--aibou-session", "supply the pipe name that serves this session");
            }
            if (replayPath is not null && (recordPath is not null || seed is not null))
            {
                throw Invalid("--aibou-replay", "a replay uses its own seed and inputs; remove --aibou-record and --aibou-seed");
            }
        }
        else if (sessionName is not null || recordPath is not null || replayPath is not null)
        {
            throw Invalid("--aibou-run", "add '--aibou-run session' before session-only options");
        }

        return new AibouRunOptions
        {
            Mode = mode,
            Frames = frames,
            SoftwareAdapter = softwareAdapter,
            ExpectedFirstPixel = expectedFirstPixel,
            ResultPath = resultPath,
            Seed = seed,
            SessionName = sessionName,
            RecordPath = recordPath,
            ReplayPath = replayPath
        };
    }

    private static string RequireValue(ReadOnlySpan<string> args, ref int index, string argument)
    {
        if (index + 1 >= args.Length)
        {
            throw Invalid(argument, "supply the required value after this option");
        }

        string? value = args[index + 1];
        if (string.IsNullOrEmpty(value) || value.StartsWith("--", StringComparison.Ordinal))
        {
            throw Invalid(argument, "supply the required value after this option");
        }

        index++;
        return value;
    }

    private static void RejectDuplicate(bool duplicate, string argument)
    {
        if (duplicate)
        {
            throw Invalid(argument, "specify this option only once");
        }
    }

    private static AibouRunArgumentException Invalid(string argument, string fix) =>
        new(argument, $"Invalid {argument}; {fix}.");

    private static bool IsHex(string value)
    {
        foreach (char character in value)
        {
            if (!Uri.IsHexDigit(character))
            {
                return false;
            }
        }

        return true;
    }
}
