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

            if (argument is "--aibou-run" or "--aibou-frames" or "--aibou-expect-pixel" or "--aibou-result")
            {
                index++;
            }
        }

        return [.. remaining];
    }

    /// <summary>Parses and validates reserved Aibou process arguments.</summary>
    /// <exception cref="AibouRunArgumentException">A reserved argument is invalid or used outside verify mode.</exception>
    public static AibouRunOptions Parse(ReadOnlySpan<string> args)
    {
        AibouRunMode mode = AibouRunMode.Normal;
        int frames = 3;
        bool softwareAdapter = false;
        string? expectedFirstPixel = null;
        string? resultPath = null;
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
                        _ => throw Invalid(argument, "use 'normal' or 'verify'")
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
                    hasVerifyOnlyOption = true;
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
                default:
                    throw Invalid(argument, "remove it or use a supported --aibou-* option");
            }
        }

        if (hasVerifyOnlyOption && mode != AibouRunMode.Verify)
        {
            throw Invalid("--aibou-run", "add '--aibou-run verify' before verify-only options");
        }

        return new AibouRunOptions
        {
            Mode = mode,
            Frames = frames,
            SoftwareAdapter = softwareAdapter,
            ExpectedFirstPixel = expectedFirstPixel,
            ResultPath = resultPath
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
