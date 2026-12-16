using Microsoft.Extensions.Hosting;

namespace Aibou.Extensions.Hosting;

internal sealed class AibouGameApplicationHostedService(
    GameApplication.GameApplication application,
    IHostApplicationLifetime lifetime) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            application.Run(stoppingToken);
        }
        finally
        {
            try { application.Stop(); }
            finally { lifetime.StopApplication(); }
        }
        return Task.CompletedTask;
    }
}
