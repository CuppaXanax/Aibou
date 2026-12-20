using System.Numerics;
using Aibou.Core.Hosting;
using Aibou.Core.Jobs;
using Aibou.World;
using Xunit;

namespace Aibou.UnitTests;

public sealed class TransformDirtyPropagationTests
{
    [Fact]
    public void DirtySubtreesPropagateParentFirstEvenWhenParentHasHigherSlot()
    {
        using var world = new EntityWorld(16, WorldSpace.Space2D | WorldSpace.Space3D);
        Entity child = world.Spawn();
        Entity leaf = world.Spawn();
        Entity unrelatedRoot = world.Spawn();
        Entity root = world.Spawn();
        child.SetParent(root);
        leaf.SetParent(child);
        child.Position = Vector3.UnitX;
        leaf.Position = Vector3.UnitX;
        root.Position = Vector3.UnitX;
        child.Position2D = Vector2.UnitX;
        leaf.Position2D = Vector2.UnitX;
        root.Position2D = Vector2.UnitX;
        unrelatedRoot.Position = Vector3.UnitY;
        unrelatedRoot.Position2D = Vector2.UnitY;
        world.PropagateSpatial();

        Assert.Equal(3f, leaf.WorldMatrix.Translation.X);
        Assert.Equal(3f, leaf.WorldMatrix2D.Translation.X);
        Assert.Equal(Vector3.UnitY, unrelatedRoot.WorldMatrix.Translation);

        root.Position = new Vector3(5, 0, 0);
        root.Position2D = new Vector2(5, 0);
        world.PropagateSpatial();

        Assert.Equal(7f, leaf.WorldMatrix.Translation.X);
        Assert.Equal(7f, leaf.WorldMatrix2D.Translation.X);
        Assert.Equal(Vector3.UnitY, unrelatedRoot.WorldMatrix.Translation);
    }

    [Fact]
    public void ParallelDisjointDirtyMarksSafelyMergeAtSharedAncestors()
    {
        using var world = new EntityWorld(256);
        Entity root = world.Spawn();
        var children = new Entity[128];
        for (int i = 0; i < children.Length; i++)
        {
            children[i] = world.Spawn();
            children[i].SetParent(root);
        }
        world.PropagateSpatial();

        Parallel.For(0, children.Length, i =>
        {
            ref Vector3 position = ref world.Transforms.GetPositionRef(children[i].Id.SlotIndex);
            position.X = i + 1;
        });
        world.PropagateSpatial();

        for (int i = 0; i < children.Length; i++)
        {
            Assert.Equal(i + 1, children[i].WorldMatrix.Translation.X);
        }
    }

    [Fact]
    public void ParallelDepthDispatchMatchesSerialAfterReparentAndStaysAllocationFree()
    {
        using var host = AibouHostBuilder.Create().AddJobScheduler(workerCount: 2).Build();
        var scheduler = host.Services.GetService<JobScheduler>()!;
        using var parallelWorld = new EntityWorld(256, WorldSpace.Space2D | WorldSpace.Space3D);
        using var serialWorld = new EntityWorld(256, WorldSpace.Space2D | WorldSpace.Space3D);
        parallelWorld.Initialize(host.Services);

        Entity[] parallelEntities = CreateWideHierarchy(parallelWorld);
        Entity[] serialEntities = CreateWideHierarchy(serialWorld);

        for (int i = 0; i < 8; i++)
        {
            parallelEntities[i + 2].SetParent(parallelEntities[1]);
            serialEntities[i + 2].SetParent(serialEntities[1]);
        }
        parallelEntities[0].Position = new Vector3(3, 4, 5);
        serialEntities[0].Position = new Vector3(3, 4, 5);
        parallelEntities[1].Position2D = new Vector2(6, 7);
        serialEntities[1].Position2D = new Vector2(6, 7);
        parallelEntities[14].Position = new Vector3(2, 1, 0);
        serialEntities[14].Position = new Vector3(2, 1, 0);
        parallelEntities[14].Position2D = new Vector2(2, 1);
        serialEntities[14].Position2D = new Vector2(2, 1);

        parallelWorld.PropagateSpatial();
        serialWorld.PropagateSpatial();
        Assert.Equal(serialWorld.Transforms.ReadOnlyWorldMatrices.ToArray(), parallelWorld.Transforms.ReadOnlyWorldMatrices.ToArray());
        Assert.Equal(serialWorld.Transforms2D.ReadOnlyWorldMatrices.ToArray(), parallelWorld.Transforms2D.ReadOnlyWorldMatrices.ToArray());

        parallelEntities[0].Position = new Vector3(9, 8, 7);
        parallelWorld.PropagateSpatial();
        parallelEntities[0].Position = new Vector3(10, 8, 7);
        long before = GC.GetAllocatedBytesForCurrentThread();
        parallelWorld.PropagateSpatial();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
        Assert.Equal(0, scheduler.LastDispatchAllocatedBytes);
    }

    [Fact]
    public void PartialRangeThenFullPropagationRetainsDirtySubtree()
    {
        using var world = new EntityWorld(16);
        Entity root = world.Spawn();
        Entity child = world.Spawn();
        Entity leaf = world.Spawn();
        child.SetParent(root);
        leaf.SetParent(child);
        child.Position = Vector3.UnitX;
        leaf.Position = Vector3.UnitX;
        world.PropagateSpatial();

        root.Position = new Vector3(5, 0, 0);
        Matrix4x4 previousLeaf = world.Transforms.ReadOnlyWorldMatrices[leaf.Id.SlotIndex];
        world.Transforms.PropagateWorldMatricesRange(root.Id.SlotIndex, root.Id.SlotIndex + 1);

        Assert.Equal(previousLeaf, world.Transforms.ReadOnlyWorldMatrices[leaf.Id.SlotIndex]);
        world.PropagateSpatial();

        Assert.Equal(7f, world.Transforms.ReadOnlyWorldMatrices[leaf.Id.SlotIndex].Translation.X);
    }

    private static Entity[] CreateWideHierarchy(EntityWorld world)
    {
        Entity rootA = world.Spawn();
        Entity rootB = world.Spawn();
        var entities = new Entity[98];
        entities[0] = rootA;
        entities[1] = rootB;
        for (int i = 2; i < entities.Length; i++)
        {
            entities[i] = world.Spawn();
            entities[i].SetParent(rootA);
            entities[i].Position = new Vector3(i, 1, 0);
            entities[i].Position2D = new Vector2(i, 1);
        }
        world.PropagateSpatial();
        return entities;
    }
}
