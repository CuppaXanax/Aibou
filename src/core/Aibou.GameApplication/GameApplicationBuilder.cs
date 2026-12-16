using Aibou.Core.Hosting;
using Aibou.Core.Time;
using System.Globalization;

namespace Aibou.GameApplication;

/// <summary>Builds a configured <see cref="GameApplication"/> from ordered configuration layers.</summary>
public sealed class GameApplicationBuilder
{
    private readonly List<Action<GameApplicationConfiguration>> _layers = new();

    private GameApplicationBuilder(string[] args)
    {
        Args = args;
    }

    /// <summary>Gets the command-line arguments supplied to the application.</summary>
    public string[] Args { get; }
    /// <summary>Gets the underlying Aibou host builder.</summary>
    public AibouHostBuilder HostBuilder { get; } = AibouHostBuilder.Create();

    /// <summary>Creates a builder with the supplied command-line arguments.</summary>
    public static GameApplicationBuilder Create(string[]? args = null) =>
        new(args is null ? [] : (string[])args.Clone());

    /// <summary>Adds an ordered configuration layer. Later layers override earlier layers.</summary>
    public GameApplicationBuilder AddConfigurationLayer(Action<GameApplicationConfiguration> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _layers.Add(configure);
        return this;
    }

    /// <summary>Adds a key/value configuration layer using the <c>Aibou:</c> key convention.</summary>
    public GameApplicationBuilder AddConfigurationLayer(IReadOnlyDictionary<string, string?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return AddConfigurationLayer(options =>
        {
            foreach (var pair in values)
                if (pair.Value is not null) Apply(options, pair.Key, pair.Value);
        });
    }

    private static void Apply(GameApplicationConfiguration options, string key, string value)
    {
        if (key.StartsWith("Aibou:", StringComparison.OrdinalIgnoreCase)) key = key[6..];
        if (key.Equals("Name", StringComparison.OrdinalIgnoreCase)) options.Name = value;
        else if (key.Equals("FixedDeltaTimeSeconds", StringComparison.OrdinalIgnoreCase))
            options.FixedDeltaTimeSeconds = double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
        else if (key.Equals("MaxDeltaTimeSeconds", StringComparison.OrdinalIgnoreCase))
            options.MaxDeltaTimeSeconds = double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    /// <summary>Configures the application layer.</summary>
    public GameApplicationBuilder Configure(Action<GameApplicationConfiguration> configure) =>
        AddConfigurationLayer(configure);

    /// <summary>Configures the underlying Aibou host.</summary>
    public GameApplicationBuilder ConfigureHost(Action<AibouHostBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(HostBuilder);
        return this;
    }

    /// <summary>Builds the application and validates its effective configuration.</summary>
    public GameApplication Build()
    {
        var configuration = new GameApplicationConfiguration();
        foreach (var layer in _layers)
            layer(configuration);
        foreach (string arg in Args)
        {
            if (!arg.StartsWith("--Aibou:", StringComparison.OrdinalIgnoreCase)) continue;
            int separator = arg.IndexOf('=', StringComparison.Ordinal);
            if (separator < 0) throw new FormatException("Expected --Aibou:Key=value.");
            Apply(configuration, arg[8..separator], arg[(separator + 1)..]);
        }
        configuration.Validate();
        var snapshot = configuration.Clone();
        HostBuilder.TryAddSingleton(_ => new SimulationClock
        {
            FixedDeltaTime = (float)snapshot.FixedDeltaTimeSeconds,
            MaxDeltaTime = (float)snapshot.MaxDeltaTimeSeconds
        });
        return new GameApplication(snapshot, HostBuilder.Build());
    }
}
