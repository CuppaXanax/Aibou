using Aibou.Core.Hosting;
using Aibou.Extensions.Cysharp;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ZLinq;
using ZLogger;

namespace Aibou.GameApplication.Tests;

public sealed class CysharpExtensionsTests
{
    [Fact]
    public void ApplicationDisposalFlushesConfiguredSink()
    {
        using var output = new MemoryStream();
        using (var app = GameApplicationBuilder.Create()
            .UseCysharp(logging => logging.AddZLoggerStream(output))
            .UseCysharp()
            .Build())
        {
            var logger = app.Host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("game");
            int[] sizes = [0, 13, 7];
            int total = sizes.AsValueEnumerable().Where(static value => value > 0).Sum();
            logger.ZLogInformation($"Uploaded {total} bytes");
        }

        Assert.Contains("Uploaded 20 bytes", System.Text.Encoding.UTF8.GetString(output.ToArray()));
    }

    [Fact]
    public void ExistingLoggerFactoryWins()
    {
        using var host = AibouHostBuilder.Create()
            .AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance)
            .UseCysharp(_ => throw new InvalidOperationException())
            .Build();
        Assert.Same(NullLoggerFactory.Instance, host.Services.GetRequiredService<ILoggerFactory>());
    }
}
