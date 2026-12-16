using Aibou.Core.Memory;

namespace Aibou.Core.Hosting;

/// <summary>Defines the contract for aibou service collection operations.</summary>
public interface IAibouServiceCollection
{
    /// <summary>Adds singleton.</summary>
    IAibouServiceCollection AddSingleton<TService>(TService instance) where TService : class;
    /// <summary>Adds singleton.</summary>
    IAibouServiceCollection AddSingleton<TService>(Func<IAibouServiceProvider, TService> factory) where TService : class;
    /// <summary>Adds subsystem.</summary>
    IAibouServiceCollection AddSubsystem<TSubsystem>(Func<IAibouServiceProvider, TSubsystem> factory) where TSubsystem : class, IEngineSubsystem;
    /// <summary>Registers frame middleware to run in the host's frame pipeline.</summary>
    IAibouServiceCollection UseFrameMiddleware<TMiddleware>(Func<IAibouServiceProvider, TMiddleware> factory) where TMiddleware : class, IFrameMiddleware;
}
