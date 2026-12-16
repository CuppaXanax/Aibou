using Aibou.GameApplication;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Aibou.Extensions.Hosting;

/// <summary>Optional integration with the Microsoft.Extensions.Hosting generic host.</summary>
public static class AibouHostingExtensions
{
    /// <summary>
    /// Registers an Aibou game application as a hosted service. Generic-host configuration is
    /// applied after the supplied application layers, so deployment settings win by default.
    /// </summary>
    public static IHostApplicationBuilder AddAibouGameApplication(
        this IHostApplicationBuilder builder,
        Action<GameApplicationBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddSingleton(sp =>
        {
            var application = GameApplicationBuilder.Create();
            configure?.Invoke(application);
            var section = sp.GetRequiredService<IConfiguration>().GetSection("Aibou");
            application.AddConfigurationLayer(section.GetChildren().ToDictionary(static c => c.Key, static c => c.Value));
            application.HostBuilder.AddSingleton(sp.GetRequiredService<ILoggerFactory>());
            return application.Build();
        });
        builder.Services.AddHostedService(sp => new AibouGameApplicationHostedService(
            sp.GetRequiredService<GameApplication.GameApplication>(),
            sp.GetRequiredService<IHostApplicationLifetime>()));
        return builder;
    }
}
