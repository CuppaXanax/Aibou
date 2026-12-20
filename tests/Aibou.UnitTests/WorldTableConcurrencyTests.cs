using Aibou.World;
using Xunit;

namespace Aibou.UnitTests;

public sealed class WorldTableConcurrencyTests
{
    private struct FirstComponent
    {
        public int Value;
    }

    private struct SecondComponent
    {
        public int Value;
    }

    [Fact]
    public void FirstAccessToDifferentComponentTablesIsSafeAndUnique()
    {
        using var world = new EntityWorld(32);
        ComponentTable<FirstComponent>? first = null;
        ComponentTable<SecondComponent>? second = null;

        Parallel.Invoke(
            () => first = world.Table<FirstComponent>(),
            () => second = world.Table<SecondComponent>());

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Same(first, world.Table<FirstComponent>());
        Assert.Same(second, world.Table<SecondComponent>());

        Entity entity = world.Spawn();
        entity.Set(new FirstComponent { Value = 11 });
        entity.Set(new SecondComponent { Value = 12 });
        Assert.Equal(11, world.Table<FirstComponent>().GetReadOnlyRef(entity.Id).Value);
        Assert.Equal(12, world.Table<SecondComponent>().GetReadOnlyRef(entity.Id).Value);
    }
}
