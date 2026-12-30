using System.Numerics;
using Aibou.Physics;
using Aibou.Plugin.Jolt;
using Xunit;

namespace Aibou.UnitTests;

public sealed class JoltNativePhysicsTests
{
    [Fact]
    public void DynamicTransformsAreReadInABatchWithoutManagedStepAllocations()
    {
        using var world = new JoltPhysicsWorld3D(new Vector3(0f, -9.81f, 0f));
        IPhysicsWorld3D physics = world;
        RigidBody3DDesc firstDesc = RigidBody3DDesc.DynamicSphere(new Vector3(0f, 4f, 0f), 0.5f);
        RigidBody3DDesc secondDesc = RigidBody3DDesc.DynamicSphere(new Vector3(4f, 6f, 0f), 0.5f);
        PhysicsBodyHandle[] handles =
        [
            world.CreateBody(in firstDesc),
            world.CreateBody(in secondDesc)
        ];
        var transforms = new PhysicsBodyTransform3D[handles.Length];

        for (int i = 0; i < 64; i++)
        {
            world.Step(1f / 60f);
            physics.ReadDynamicBodyTransforms(handles, transforms);
        }

        Assert.All(transforms, transform => Assert.True(transform.IsAwake));
        float firstBodyY = transforms[0].Position.Y;
        float secondBodyY = transforms[1].Position.Y;

        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            world.Step(1f / 60f);
            physics.ReadDynamicBodyTransforms(handles, transforms);
        }
        long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

        Assert.Equal(0, allocatedBytes);
        Assert.True(transforms[0].Position.Y < firstBodyY);
        Assert.True(transforms[1].Position.Y < secondBodyY);
    }
}
