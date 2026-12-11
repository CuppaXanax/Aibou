using Aibou.Core.Memory;

namespace Aibou.Core.Hosting;

/// <summary>
/// Resolves registered engine services during host initialization so per-frame execution performs no container lookups or reflection.
/// </summary>
internal sealed class AibouServiceProvider : IAibouServiceProvider
{
    private readonly Dictionary<Type, List<Func<IAibouServiceProvider, object>>> _factories;
    private readonly Dictionary<Type, List<object>> _resolved = new();

    public AibouServiceProvider(Dictionary<Type, List<Func<IAibouServiceProvider, object>>> factories)
    {
        _factories = factories;
    }

    public T GetRequiredService<T>() where T : class =>
        GetService<T>() ?? throw new InvalidOperationException($"Required service '{typeof(T).FullName}' is not registered.");

    public T? GetService<T>() where T : class
    {
        var list = ResolveAll(typeof(T));
        return list.Count > 0 ? (T)list[^1] : null;
    }

    public IReadOnlyList<T> GetServices<T>() where T : class
    {
        var list = ResolveAll(typeof(T));
        var result = new T[list.Count];
        for (int i = 0; i < list.Count; i++) result[i] = (T)list[i];
        return result;
    }

    private static readonly List<object> EmptyList = [];

    private List<object> ResolveAll(Type serviceType)
    {
        if (_resolved.TryGetValue(serviceType, out var cached))
            return cached;

        if (!_factories.TryGetValue(serviceType, out var factoryList))
            return EmptyList;

        var instances = new List<object>(factoryList.Count);
        _resolved[serviceType] = instances;
        foreach (var factory in factoryList)
        {
            instances.Add(factory(this));
        }
        return instances;
    }
}
