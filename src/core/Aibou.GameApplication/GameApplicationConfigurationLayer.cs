namespace Aibou.GameApplication;

/// <summary>Ordered configuration sources. Higher values override lower values.</summary>
public enum GameApplicationConfigurationLayer
{
    /// <summary>Engine defaults and engine-wide policy.</summary>
    Engine,
    /// <summary>Game-specific settings.</summary>
    Game,
    /// <summary>Platform-specific settings.</summary>
    Platform,
    /// <summary>Development and diagnostic settings.</summary>
    Development,
    /// <summary>Player preferences.</summary>
    Player,
    /// <summary>Deployment or command-line overrides.</summary>
    CommandLine
}
