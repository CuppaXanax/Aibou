using Aibou.Core.Memory;

namespace Aibou.Core.Hosting;

public interface IAibouServiceCollection
{
    IAibouServiceCollection AddSingleton<TService>(TService instance) where TService : class;
    IAibouServiceCollection AddSingleton<TService>(Func<IAibouServiceProvider, TService> factory) where TService : class;
    IAibouServiceCollection AddSubsystem<TSubsystem>(Func<IAibouServiceProvider, TSubsystem> factory) where TSubsystem : class, IEngineSubsystem;
    IAibouServiceCollection UseFrameMiddleware<TMiddleware>(Func<IAibouServiceProvider, TMiddleware> factory) where TMiddleware : class, IFrameMiddleware;
}
