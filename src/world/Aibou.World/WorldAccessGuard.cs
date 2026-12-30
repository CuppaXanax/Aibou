namespace Aibou.World;

internal static class WorldAccessGuard
{
    internal static void CheckRead(EntityWorld? world, Type component) => world?.CheckAccess(component, write: false);
    internal static void CheckWrite(EntityWorld? world, Type component) => world?.CheckAccess(component, write: true);
}
