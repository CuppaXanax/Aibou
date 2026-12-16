using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Aibou.Extensions.Hosting;

internal sealed class AibouGameApplicationHostedService(
    GameApplication.GameApplication application,
    IHostApplicationLifetime lifetime,
    ILogger<AibouGameApplicationHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        try
        {
            AibouHostingLog.ApplicationStarting(logger, application.Configuration.Name);
            application.Run(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host shutdown requested this cancellation; the finally block still releases the application.
        }
        catch (Exception exception)
        {
            AibouHostingLog.ApplicationFailed(logger, application.Configuration.Name, exception);
            throw;
        }
        finally
        {
            try
            {
                application.Stop();
                AibouHostingLog.ApplicationStopped(logger, application.Configuration.Name);
            }
            finally
            {
                lifetime.StopApplication();
            }
        }
    }
}
