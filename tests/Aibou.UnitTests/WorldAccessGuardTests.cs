using Aibou.World;
using Xunit;

namespace Aibou.UnitTests;

public sealed class WorldAccessGuardTests
{
    private struct Position
    {
        public int Value;
    }

    private struct Other
    {
        public int Value;
    }

    private sealed class UndeclaredIndirectWriteSystem : IWorldSystem
    {
        public TickPhase Phase => TickPhase.FixedPhysics;
        public SystemAccessDescriptor Access { get; } = new SystemAccessDescriptor().Read<Position>();

        public void Execute(EntityWorld world, float deltaTime) => WriteInHelper(world.Table<Other>());

        private static void WriteInHelper(ComponentTable<Other> table) =>
            table.Set(default, new Other { Value = 1 });
    }

    private sealed class DeclaredReadSystem : IWorldSystem
    {
        public TickPhase Phase => TickPhase.FixedPhysics;
        public SystemAccessDescriptor Access { get; } = new SystemAccessDescriptor().Read<Position>();

        public void Execute(EntityWorld world, float deltaTime)
        {
            ReadOnlySpan<Position> positions = world.Table<Position>().ReadOnlyValues;
            _ = positions.Length;
        }
    }

    private sealed class UndeclaredTransformWriteSystem : IWorldSystem
    {
        private readonly EntityId _entity;

        public UndeclaredTransformWriteSystem(EntityId entity) => _entity = entity;

        public TickPhase Phase => TickPhase.FixedPhysics;
        public SystemAccessDescriptor Access { get; } = new SystemAccessDescriptor().Read<Transform3DAccess>();

        public void Execute(EntityWorld world, float deltaTime) => WriteTransformInHelper(world.Transforms, _entity.SlotIndex);

        private static void WriteTransformInHelper(TransformStorage transforms, int slot) =>
            transforms.GetPositionRef(slot) = default;
    }

    private sealed class ReplaceableAccessSystem : IWorldSystem
    {
        public TickPhase Phase => TickPhase.FixedPhysics;
        public SystemAccessDescriptor Access { get; set; } = new();
        public void Execute(EntityWorld world, float deltaTime) { }
    }

    [Fact]
    public void DevelopmentGuardTracksIndirectComponentTouches()
    {
#if DEBUG
        using var world = new EntityWorld(8);
        world.AddSystem(new UndeclaredIndirectWriteSystem());

        Assert.Throws<InvalidOperationException>(() => world.StepFixed(1f / 60f));
#endif
    }

    [Fact]
    public void DeclaredReadIsAcceptedAndDescriptorIsFrozenOnRegistration()
    {
        using var world = new EntityWorld(8);
        Entity entity = world.Spawn();
        entity.Set(new Position { Value = 7 });
        var system = new DeclaredReadSystem();
        world.AddSystem(system);

        Assert.Throws<InvalidOperationException>(() => system.Access.Write<Position>());
        world.StepFixed(1f / 60f);
    }

    [Fact]
    public void DevelopmentGuardDistinguishesReadOnlyTransformAccessFromMutableReferences()
    {
#if DEBUG
        using var world = new EntityWorld(8);
        Entity entity = world.Spawn();
        world.AddSystem(new UndeclaredTransformWriteSystem(entity.Id));

        Assert.Throws<InvalidOperationException>(() => world.StepFixed(1f / 60f));
#endif
    }

    [Fact]
    public void ReplacingARegisteredDescriptorInvalidatesSystemExecution()
    {
        using var world = new EntityWorld(8);
        var system = new ReplaceableAccessSystem();
        world.AddSystem(system);
        system.Access = new SystemAccessDescriptor().Read<Position>();

        Assert.Throws<InvalidOperationException>(() => world.StepFixed(1f / 60f));
    }
}
