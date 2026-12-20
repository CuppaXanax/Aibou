using Aibou.World;
using Xunit;

namespace Aibou.UnitTests;

public sealed class ComponentJoinTests
{
    private struct Position
    {
        public int Value;
    }

    private struct Velocity
    {
        public int Value;
    }

    private struct Tag
    {
        public int Value;
    }

    private struct Hidden
    {
        public int Value;
    }

    private struct Extra
    {
        public int Value;
    }

    private struct OtherHidden
    {
        public int Value;
    }

    [Fact]
    public void TwoComponentJoinSupportsOptionalAndExcludedComponentsWithDeterministicOrder()
    {
        using var world = new EntityWorld(8);
        Entity a = world.Spawn();
        Entity b = world.Spawn();
        Entity c = world.Spawn();
        Entity d = world.Spawn();
        Entity e = world.Spawn();
        a.Set(new Position { Value = 10 });
        a.Set(new Velocity { Value = 1 });
        a.Set(new Tag { Value = 100 });
        b.Set(new Position { Value = 20 });
        b.Set(new Velocity { Value = 2 });
        b.Set(new Extra { Value = 200 });
        c.Set(new Position { Value = 30 });
        c.Set(new Velocity { Value = 3 });
        c.Set(new Hidden { Value = 1 });
        d.Set(new Position { Value = 40 });
        e.Set(new Position { Value = 50 });
        e.Set(new Velocity { Value = 5 });
        e.Set(new OtherHidden { Value = 1 });

        var joined = world.Join<Position, Velocity>(JoinIterationOrder.Deterministic)
            .WithOptional<Tag>()
            .WithOptional<Extra>()
            .Without<Hidden>()
            .Without<OtherHidden>();
        var result = new List<int>();
        var optional = new List<bool>();
        foreach (var row in joined)
        {
            result.Add(row.Entity.SlotIndex);
            row.First.Value += row.ReadSecond.Value;
            optional.Add(row.HasOptional<Tag>());
            if (optional[^1])
            {
                row.GetOptional<Tag>().Value++;
            }
            if (row.HasOptional<Extra>())
            {
                Assert.Equal(200, row.GetOptionalReadOnly<Extra>().Value);
            }
        }

        Assert.Equal(new[] { a.Id.SlotIndex, b.Id.SlotIndex }, result);
        Assert.Equal(new[] { true, false }, optional);
        Assert.Equal(11, a.GetRef<Position>().Value);
        Assert.Equal(101, a.GetRef<Tag>().Value);
        Assert.True(b.Has<Extra>());
    }

    [Fact]
    public void DenseJoinUsesCurrentSmallestTableOrderAndThreeComponentJoinMatchesIntersection()
    {
        using var world = new EntityWorld(8);
        Entity first = world.Spawn();
        Entity second = world.Spawn();
        Entity third = world.Spawn();
        first.Set(new Position { Value = 1 });
        first.Set(new Velocity { Value = 1 });
        first.Set(new Tag { Value = 1 });
        second.Set(new Position { Value = 2 });
        second.Set(new Velocity { Value = 2 });
        second.Set(new Tag { Value = 2 });
        third.Set(new Position { Value = 3 });
        third.Set(new Velocity { Value = 3 });
        third.Set(new Tag { Value = 3 });

        var positions = world.Table<Position>();
        Assert.True(positions.Remove(first.Id));
        positions.Set(first.Id, new Position { Value = 1 });

        var dense = new List<int>();
        foreach (var row in world.Join<Position, Velocity>(JoinIterationOrder.Dense))
        {
            dense.Add(row.Entity.SlotIndex);
        }
        var deterministic = new List<int>();
        foreach (var row in world.Join<Position, Velocity>(JoinIterationOrder.Deterministic))
        {
            deterministic.Add(row.Entity.SlotIndex);
        }

        Assert.Equal(new[] { third.Id.SlotIndex, second.Id.SlotIndex, first.Id.SlotIndex }, dense);
        Assert.Equal(new[] { first.Id.SlotIndex, second.Id.SlotIndex, third.Id.SlotIndex }, deterministic);

        var triple = new List<int>();
        foreach (var row in world.Join<Position, Velocity, Tag>(JoinIterationOrder.Deterministic))
        {
            triple.Add(row.ReadFirst.Value + row.ReadSecond.Value + row.ReadThird.Value);
        }
        Assert.Equal(new[] { 3, 6, 9 }, triple);
    }

    [Fact]
    public void WarmedJoinsDoNotAllocate()
    {
        using var world = new EntityWorld(16);
        for (int i = 0; i < 8; i++)
        {
            Entity entity = world.Spawn();
            entity.Set(new Position { Value = i });
            entity.Set(new Velocity { Value = i });
            if ((i & 1) == 0)
            {
                entity.Set(new Tag { Value = i });
            }
        }

        var query = world.Join<Position, Velocity>(JoinIterationOrder.Dense).WithOptional<Tag>();
        int warm = Count(query);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 8; i++)
        {
            if (warm != Count(query))
            {
                throw new InvalidOperationException("The warmed join returned an inconsistent match count.");
            }
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
    }

    private static int Count(ComponentJoin<Position, Velocity> query)
    {
        int count = 0;
        foreach (var row in query)
        {
            if (row.HasOptional<Tag>())
            {
                count++;
            }
        }
        return count;
    }
}
