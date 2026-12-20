using System.Diagnostics;

namespace Aibou.World;

internal static class WorldAccessGuard
{
#if DEBUG
#pragma warning disable AIBOU012 // Active system metadata is per-thread and restored by the execution scope, not host-scoped state.
    [ThreadStatic]
    private static EntityWorld? _world;

    [ThreadStatic]
    private static IWorldSystem? _system;

    [ThreadStatic]
    private static SystemAccessDescriptor? _access;
#pragma warning restore AIBOU012
#endif

    internal static Scope Enter(EntityWorld world, IWorldSystem system, SystemAccessDescriptor? access)
    {
#if DEBUG
        var scope = new Scope(_world, _system, _access);
        _world = world;
        _system = system;
        _access = access;
        return scope;
#else
        return default;
#endif
    }

    [Conditional("DEBUG")]
    internal static void CheckRead(EntityWorld? world, Type component)
    {
        Check(world, component, write: false);
    }

    [Conditional("DEBUG")]
    internal static void CheckWrite(EntityWorld? world, Type component)
    {
        Check(world, component, write: true);
    }

    private static void Check(EntityWorld? world, Type component, bool write)
    {
#if DEBUG
        if (world is null || !ReferenceEquals(world, _world) || _access is null)
        {
            return;
        }

        bool allowed = write ? _access.AllowsWrite(component) : _access.AllowsRead(component);
        if (!allowed)
        {
            string operation = write ? "write" : "read";
            throw new InvalidOperationException(
                $"System {_system?.GetType().Name} attempted an undeclared {operation} of {component.Name}.");
        }
#endif
    }

    internal readonly struct Scope : IDisposable
    {
#if DEBUG
        private readonly EntityWorld? _previousWorld;
        private readonly IWorldSystem? _previousSystem;
        private readonly SystemAccessDescriptor? _previousAccess;
#endif

        internal Scope(
            EntityWorld? previousWorld,
            IWorldSystem? previousSystem,
            SystemAccessDescriptor? previousAccess)
        {
#if DEBUG
            _previousWorld = previousWorld;
            _previousSystem = previousSystem;
            _previousAccess = previousAccess;
#endif
        }

        public void Dispose()
        {
#if DEBUG
            _world = _previousWorld;
            _system = _previousSystem;
            _access = _previousAccess;
#endif
        }
    }
}
