using System.Globalization;
using System.Security.Cryptography;
using Aibou.Core.Hosting;
using Aibou.Core.Time;

namespace Aibou.GameApplication;

/// <summary>Builds a configured <see cref="GameApplication"/> from ordered configuration layers.</summary>
public sealed class GameApplicationBuilder
{
    private readonly List<Action<GameApplicationConfiguration>>[] _layers =
        Enumerable.Range(0, Enum.GetValues<GameApplicationConfigLayer>().Length)
            .Select(static _ => new List<Action<GameApplicationConfiguration>>())
            .ToArray();
    private GameApplicationConfiguration? _configurationSnapshot;
    private readonly AibouRunArgumentException? _runArgumentException;
    private readonly SessionRecording? _replay;

    private GameApplicationBuilder(string[] args)
    {
        try
        {
            RunOptions = AibouRunOptions.Parse(args);
            if (RunOptions.ReplayPath is not null)
            {
                _replay = LoadReplay(RunOptions.ReplayPath);
            }
        }
        catch (AibouRunArgumentException exception)
        {
            _runArgumentException = exception;
            RunOptions = new AibouRunOptions();
        }

        Args = AibouRunOptions.RemoveReservedArguments(args);
        HostBuilder.AddSingleton(RunOptions);
        Environment = GameApplicationEnvironment.CreateForEntryAssembly();
        HostBuilder.AddSingleton(Environment);
    }

    /// <summary>Gets the command-line arguments supplied to the application.</summary>
    public string[] Args { get; }
    /// <summary>Gets the parsed Aibou run options.</summary>
    public AibouRunOptions RunOptions { get; }
    /// <summary>Gets the build environment for the entry assembly.</summary>
    public GameApplicationEnvironment Environment { get; }
    /// <summary>Gets the underlying Aibou host builder.</summary>
    public AibouHostBuilder HostBuilder { get; } = AibouHostBuilder.Create();

    /// <summary>Creates a builder with the supplied command-line arguments.</summary>
    public static GameApplicationBuilder Create(string[]? args = null) =>
        new(args is null ? [] : (string[])args.Clone());

    /// <summary>Adds a game configuration layer. Use the overload with an explicit layer to set precedence.</summary>
    public GameApplicationBuilder AddConfigurationLayer(Action<GameApplicationConfiguration> configure)
        => AddConfigurationLayer(GameApplicationConfigLayer.Game, configure);

    /// <summary>Adds a configuration layer. Higher-precedence layers override lower-precedence layers.</summary>
    public GameApplicationBuilder AddConfigurationLayer(
        GameApplicationConfigLayer layer,
        Action<GameApplicationConfiguration> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        EnsureConfigurationNotFrozen();
        if (!Enum.IsDefined(layer))
        {
            throw new ArgumentOutOfRangeException(nameof(layer));
        }

        _layers[(int)layer].Add(configure);
        return this;
    }

    /// <summary>Adds a key/value configuration layer using the <c>Aibou:</c> key convention.</summary>
    public GameApplicationBuilder AddConfigurationLayer(IReadOnlyDictionary<string, string?> values)
        => AddConfigurationLayer(GameApplicationConfigLayer.Game, values);

    /// <summary>Adds a key/value configuration layer using the <c>Aibou:</c> key convention.</summary>
    public GameApplicationBuilder AddConfigurationLayer(
        GameApplicationConfigLayer layer,
        IReadOnlyDictionary<string, string?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return AddConfigurationLayer(layer, options =>
        {
            foreach (var pair in values)
            {
                if (pair.Value is not null)
                {
                    Apply(options, pair.Key, pair.Value);
                }
            }
        });
    }

    private static void Apply(GameApplicationConfiguration options, string key, string value)
    {
        if (key.StartsWith("Aibou:", StringComparison.OrdinalIgnoreCase))
        {
            key = key[6..];
        }

        if (key.Equals("Name", StringComparison.OrdinalIgnoreCase))
        {
            options.Name = value;
        }
        else if (key.Equals("FixedDeltaTimeSeconds", StringComparison.OrdinalIgnoreCase))
        {
            options.FixedDeltaTimeSeconds = double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
        }
        else if (key.Equals("MaxDeltaTimeSeconds", StringComparison.OrdinalIgnoreCase))
        {
            options.MaxDeltaTimeSeconds = double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
        }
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

    /// <summary>
    /// Gets a snapshot of the configured values. Validation occurs when the final configuration is
    /// built, after any higher-precedence integrations have applied their settings. Configuration
    /// delegates are evaluated once; further configuration layers cannot be added after this call.
    /// </summary>
    public GameApplicationConfiguration GetConfigurationSnapshot()
    {
        if (_configurationSnapshot is not null)
        {
            return _configurationSnapshot.Clone();
        }

        var configuration = new GameApplicationConfiguration();
        foreach (List<Action<GameApplicationConfiguration>> layer in _layers)
        {
            foreach (Action<GameApplicationConfiguration> configure in layer)
            {
                configure(configuration);
            }
        }

        foreach (string arg in Args)
        {
            if (!arg.StartsWith("--Aibou:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int separator = arg.IndexOf('=', StringComparison.Ordinal);
            if (separator < 0)
            {
                throw new FormatException("Expected --Aibou:Key=value.");
            }

            Apply(configuration, arg[8..separator], arg[(separator + 1)..]);
        }
        _configurationSnapshot = configuration.Clone();
        return _configurationSnapshot.Clone();
    }

    /// <summary>Builds the application using this builder's effective configuration.</summary>
    public GameApplication Build() => Build(GetConfigurationSnapshot());

    /// <summary>
    /// Builds the application using a previously finalized configuration, for integrations that
    /// apply additional configuration providers before constructing the host.
    /// </summary>
    public GameApplication Build(GameApplicationConfiguration effectiveConfiguration)
    {
        ArgumentNullException.ThrowIfNull(effectiveConfiguration);
        effectiveConfiguration.Validate();
        var snapshot = effectiveConfiguration.Clone();
        _configurationSnapshot = snapshot.Clone();
        HostBuilder.TryAddSingleton(_ => new SimulationClock
        {
            FixedDeltaTime = (float)snapshot.FixedDeltaTimeSeconds,
            MaxDeltaTime = (float)snapshot.MaxDeltaTimeSeconds
        });
        HostBuilder.TryAddSingleton(_ => new SimulationRandom(ResolveSeed()));
        return new GameApplication(snapshot, HostBuilder.Build(), _runArgumentException, _replay);
    }

    // Only normal play is unpredictable by default; verify and session runs repeat unless told otherwise.
    private int ResolveSeed() => _replay?.Seed
        ?? RunOptions.Seed
        ?? (RunOptions.Mode == AibouRunMode.Normal ? RandomNumberGenerator.GetInt32(int.MaxValue) : 1);

    private static SessionRecording LoadReplay(string path)
    {
        try
        {
            return SessionRecording.Load(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw new AibouRunArgumentException("--aibou-replay", $"Invalid --aibou-replay; {exception.Message}");
        }
    }

    private void EnsureConfigurationNotFrozen()
    {
        if (_configurationSnapshot is not null)
        {
            throw new InvalidOperationException("Configuration layers cannot be added after the effective snapshot is created.");
        }
    }
}
