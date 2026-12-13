using Aibou.Core.Memory;

namespace Aibou.Core.Hosting;

/// <summary>Defines the contract for aibou service provider operations.</summary>
public interface IAibouServiceProvider
{
    /// <summary>Gets the required service.</summary>
    T GetRequiredService<T>() where T : class;
    /// <summary>Gets the service.</summary>
    T? GetService<T>() where T : class;
    /// <summary>Gets the services.</summary>
    IReadOnlyList<T> GetServices<T>() where T : class;
}
