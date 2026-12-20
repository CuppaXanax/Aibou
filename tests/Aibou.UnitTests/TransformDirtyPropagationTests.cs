using System.Numerics;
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
}
