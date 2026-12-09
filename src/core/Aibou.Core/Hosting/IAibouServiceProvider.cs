using Aibou.Core.Memory;

namespace Aibou.Core.Hosting;

public interface IAibouServiceProvider
{
    T GetRequiredService<T>() where T : class;
    T? GetService<T>() where T : class;
    IReadOnlyList<T> GetServices<T>() where T : class;
}
