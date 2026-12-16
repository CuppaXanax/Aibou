using System.Globalization;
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
    /// <see cref="GameApplicationConfiguration"/>. Additional options configuration participates
    /// in normal dependency-injection registration order.
    /// </summary>
    public static IHostApplicationBuilder AddAibouGameApplication(
        this IHostApplicationBuilder builder,
        Action<GameApplicationBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var applicationBuilder = GameApplicationBuilder.Create();
        configure?.Invoke(applicationBuilder);
        GameApplicationConfiguration applicationConfiguration =
            applicationBuilder.GetConfigurationSnapshot();
        IConfiguration configuration = builder.Configuration;

        var baseline = new ConfigureNamedOptions<GameApplicationConfiguration>(
            Options.DefaultName,
            options => Copy(applicationConfiguration, options));
        int configureIndex = 0;
        while (configureIndex < builder.Services.Count &&
            builder.Services[configureIndex].ServiceType != typeof(IConfigureOptions<GameApplicationConfiguration>))
        {
            configureIndex++;
        }

        builder.Services.Insert(
            configureIndex,
            ServiceDescriptor.Singleton<IConfigureOptions<GameApplicationConfiguration>>(baseline));

        builder.Services.AddOptions<GameApplicationConfiguration>()
            .Configure(options => ApplyConfiguration(options, configuration))
            .Validate(IsValid, "The effective Aibou application configuration is invalid.")
            .ValidateOnStart();

        builder.Services.AddSingleton(sp =>
        {
            GameApplicationConfiguration options =
                sp.GetRequiredService<IOptions<GameApplicationConfiguration>>().Value;
            applicationBuilder.HostBuilder.AddSingleton(sp.GetRequiredService<ILoggerFactory>());
            return applicationBuilder.Build(options);
        });
        builder.Services.AddHostedService(sp => new AibouGameApplicationHostedService(
            sp.GetRequiredService<GameApplication.GameApplication>(),
            sp.GetRequiredService<IHostApplicationLifetime>(),
            sp.GetRequiredService<ILogger<AibouGameApplicationHostedService>>()));
        return builder;
    }

    private static void ApplyConfiguration(GameApplicationConfiguration options, IConfiguration configuration)
    {
        IConfigurationSection root = configuration.GetSection("Aibou");
        foreach (GameApplicationConfigurationLayer layer in Enum.GetValues<GameApplicationConfigurationLayer>())
        {
            ApplySection(options, root.GetSection(layer.ToString()));
        }

        foreach (IConfigurationSection setting in root.GetChildren())
        {
            if (Enum.TryParse(setting.Key, ignoreCase: true, out GameApplicationConfigurationLayer _))
            {
                continue;
            }

            if (setting.Value is not null)
            {
                ApplySetting(options, setting.Key, setting.Value);
            }
        }
    }

    private static void ApplySection(GameApplicationConfiguration options, IConfigurationSection section)
    {
        foreach (IConfigurationSection setting in section.GetChildren())
        {
            if (setting.Value is not null)
            {
                ApplySetting(options, setting.Key, setting.Value);
            }
        }
    }

    private static void ApplySetting(GameApplicationConfiguration options, string key, string value)
    {
        if (key.Equals(nameof(GameApplicationConfiguration.Name), StringComparison.OrdinalIgnoreCase))
        {
            options.Name = value;
        }
        else if (key.Equals(nameof(GameApplicationConfiguration.FixedDeltaTimeSeconds), StringComparison.OrdinalIgnoreCase))
        {
            options.FixedDeltaTimeSeconds = double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
        }
        else if (key.Equals(nameof(GameApplicationConfiguration.MaxDeltaTimeSeconds), StringComparison.OrdinalIgnoreCase))
        {
            options.MaxDeltaTimeSeconds = double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
        }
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

    private static void Copy(GameApplicationConfiguration source, GameApplicationConfiguration target)
    {
        target.Name = source.Name;
        target.FixedDeltaTimeSeconds = source.FixedDeltaTimeSeconds;
        target.MaxDeltaTimeSeconds = source.MaxDeltaTimeSeconds;
    }
}
