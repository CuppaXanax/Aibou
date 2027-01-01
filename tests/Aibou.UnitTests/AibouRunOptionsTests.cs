using Aibou.Core.Hosting;
using Aibou.GameApplication;
using Xunit;

namespace Aibou.UnitTests;

public sealed class AibouRunOptionsTests
{
    [Fact]
    public void Parse_accepts_verify_options_and_normalizes_pixel_hex()
    {
        AibouRunOptions options = AibouRunOptions.Parse(
        [
            "--aibou-run", "verify",
            "--aibou-frames", "12",
            "--aibou-software",
            "--aibou-expect-pixel", "6495edff",
            "--aibou-result", "verify.json"
        ]);

        Assert.Equal(AibouRunMode.Verify, options.Mode);
        Assert.Equal(12, options.Frames);
        Assert.True(options.SoftwareAdapter);
        Assert.Equal("6495EDFF", options.ExpectedFirstPixel);
        Assert.Equal("verify.json", options.ResultPath);
    }

    [Fact]
    public void Parse_accepts_session_options()
    {
        AibouRunOptions options = AibouRunOptions.Parse(
            ["--aibou-run", "session", "--aibou-session", "game", "--aibou-seed", "-5", "--aibou-record", "run.json"]);

        Assert.Equal(AibouRunMode.Session, options.Mode);
        Assert.Equal("game", options.SessionName);
        Assert.Equal(-5, options.Seed);
        Assert.Equal("run.json", options.RecordPath);
    }

    [Theory]
    [InlineData("--aibou-unknown")]
    [InlineData("--aibou-frames")]
    [InlineData("--aibou-frames", "0")]
    [InlineData("--aibou-frames", "10001")]
    [InlineData("--aibou-frames", "many")]
    [InlineData("--aibou-expect-pixel", "1234")]
    [InlineData("--aibou-expect-pixel", "6495EDFG")]
    [InlineData("--aibou-result")]
    [InlineData("--aibou-software")]
    [InlineData("--aibou-run")]
    [InlineData("--aibou-run", "invalid")]
    [InlineData("--aibou-run", "verify", "--aibou-frames", "1", "--aibou-frames", "2")]
    [InlineData("--aibou-run", "session")]
    [InlineData("--aibou-session", "game")]
    [InlineData("--aibou-seed", "many")]
    [InlineData("--aibou-record", "run.json")]
    [InlineData("--aibou-replay", "run.json")]
    [InlineData("--aibou-run", "session", "--aibou-session", "game", "--aibou-replay", "a.json", "--aibou-seed", "1")]
    [InlineData("--aibou-run", "session", "--aibou-session", "game", "--aibou-replay", "a.json", "--aibou-record", "b.json")]
    public void Parse_rejects_invalid_or_verify_only_arguments(params string[] args)
    {
        AibouRunArgumentException exception = Assert.Throws<AibouRunArgumentException>(
            () => AibouRunOptions.Parse(args));

        Assert.StartsWith("--aibou-", exception.Argument, StringComparison.Ordinal);
        Assert.Contains(exception.Argument, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_strips_reserved_arguments_but_preserves_configuration_arguments()
    {
        GameApplicationBuilder builder = GameApplicationBuilder.Create(
            ["--aibou-run", "verify", "--aibou-frames", "4", "--Aibou:Name=game"]);

        Assert.Equal(new[] { "--Aibou:Name=game" }, builder.Args);
        Assert.Equal(4, builder.RunOptions.Frames);
    }
}
