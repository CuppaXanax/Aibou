using Aibou.GameApplication;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Aibou.Extensions.Hosting;

/// <summary>Optional integration with the Microsoft.Extensions.Hosting generic host.</summary>
public static class AibouHostingExtensions
{
    /// <summary>
    /// Registers an Aibou game application as a hosted service. Generic-host configuration is
    /// applied after the supplied application layers, so deployment settings win by default.
    /// The validated host snapshot is also available as <see cref="IOptions{TOptions}"/> for
    /// <see cref="GameApplicationConfiguration"/>.
    /// </summary>
    public static IHostApplicationBuilder AddAibouGameApplication(
        this IHostApplicationBuilder builder,
        Action<GameApplicationBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        IConfiguration configuration = builder.Configuration;
        builder.Services.AddOptions<GameApplicationConfiguration>()
            .Configure(options => ApplyConfiguration(options, configuration))
            .Validate(IsValid, "The effective Aibou application configuration is invalid.")
            .ValidateOnStart();

        builder.Services.AddOptions<AibouHostingOptions>()
            .Configure(options => ApplyConfiguration(options, configuration));

        builder.Services.AddSingleton(sp =>
        {
            var application = GameApplicationBuilder.Create();
            configure?.Invoke(application);
            AibouHostingOptions options =
                sp.GetRequiredService<IOptions<AibouHostingOptions>>().Value;
            application.AddConfigurationLayer(
                GameApplicationConfigurationLayer.CommandLine,
                target => Copy(options, target));
            application.HostBuilder.AddSingleton(sp.GetRequiredService<ILoggerFactory>());
            return application.Build();
        });
        builder.Services.AddHostedService(sp => new AibouGameApplicationHostedService(
            sp.GetRequiredService<GameApplication.GameApplication>(),
            sp.GetRequiredService<IHostApplicationLifetime>(),
            sp.GetRequiredService<ILogger<AibouGameApplicationHostedService>>()));
        return builder;
    }

    private static void ApplyConfiguration(AibouHostingOptions options, IConfiguration configuration)
    {
        IConfigurationSection root = configuration.GetSection("Aibou");
        foreach (GameApplicationConfigurationLayer layer in Enum.GetValues<GameApplicationConfigurationLayer>())
            ApplySection(options, root.GetSection(layer.ToString()));

        foreach (IConfigurationSection setting in root.GetChildren())
        {
            if (Enum.TryParse(setting.Key, ignoreCase: true, out GameApplicationConfigurationLayer _))
                continue;
            if (setting.Value is not null)
                ApplySetting(options, setting.Key, setting.Value);
        }
    }

    private static void ApplyConfiguration(GameApplicationConfiguration options, IConfiguration configuration)
    {
        var overrides = new AibouHostingOptions();
        ApplyConfiguration(overrides, configuration);
        Copy(overrides, options);
    }

    private static void ApplySection(AibouHostingOptions options, IConfigurationSection section)
    {
        foreach (IConfigurationSection setting in section.GetChildren())
            if (setting.Value is not null)
                ApplySetting(options, setting.Key, setting.Value);
    }

    private static void ApplySetting(AibouHostingOptions options, string key, string value)
    {
        if (key.Equals(nameof(GameApplicationConfiguration.Name), StringComparison.OrdinalIgnoreCase))
            options.Name = value;
        else if (key.Equals(nameof(GameApplicationConfiguration.FixedDeltaTimeSeconds), StringComparison.OrdinalIgnoreCase))
            options.FixedDeltaTimeSeconds = double.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        else if (key.Equals(nameof(GameApplicationConfiguration.MaxDeltaTimeSeconds), StringComparison.OrdinalIgnoreCase))
            options.MaxDeltaTimeSeconds = double.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static bool IsValid(GameApplicationConfiguration options)
    {
        try
        {
            options.Validate();
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static void Copy(AibouHostingOptions source, GameApplicationConfiguration target)
    {
        if (source.Name is not null) target.Name = source.Name;
        if (source.FixedDeltaTimeSeconds is double fixedDelta) target.FixedDeltaTimeSeconds = fixedDelta;
        if (source.MaxDeltaTimeSeconds is double maxDelta) target.MaxDeltaTimeSeconds = maxDelta;
    }
}
