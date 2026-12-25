using System.Numerics;
using System.Reflection;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Math;
using Aibou.Networking;
using Aibou.Rendering;
using Aibou.Rendering.Lighting;
using Aibou.World;
using Xunit;

namespace Aibou.UnitTests;

public sealed class FloatingOriginTests
{
    [Fact]
    public void RenderScene_RepeatedShiftsKeepSeaAndVolumeGloballyAnchored()
    {
        var scene = new RenderScene(8);
        var controller = new WorldOriginController(8);
        controller.RegisterListener(scene);
        scene.Atmosphere.SeaLevel = 5;
        Vector3 center = new(8, 10, 12);
        scene.Atmosphere.Volumes.Add(new AtmosphereVolume(center, Vector3.One, 0.1f, Vector3.One));
        foreach (Vector3 travel in new[] { new Vector3(32, 6, -32), new Vector3(-48, -10, 16) })
        {
            Assert.True(controller.TryRecenter(travel, out _));
            Assert.Equal(controller.CurrentOrigin, scene.Origin);
            Assert.Equal(5d, scene.Origin.Y + scene.Atmosphere.SeaLevel);
            Assert.Equal(WorldPosition.FromLocal(center, default),
                WorldPosition.FromLocal(scene.Atmosphere.Volumes[0].Center, scene.Origin));
        }
        scene.ShiftOrigin(new Vector3(-16, -4, -16));
        Assert.Equal(0d, scene.Origin.Y);
        Assert.Equal(5f, scene.Atmosphere.SeaLevel);
    }

    private sealed class RecordingListener : IWorldOriginShiftListener
    {
        public int CallCount { get; private set; }
        public Vector3 LastDelta { get; private set; }
        public WorldOrigin LastOrigin { get; private set; }

        public void OnOriginShifted(Vector3 localShiftDelta, in WorldOrigin newOrigin)
        {
            CallCount++;
            LastDelta = localShiftDelta;
            LastOrigin = newOrigin;
        }
    }

    [Fact]
    public void WorldOriginController_TravelsOneMillionKilometers_MaintainsSubMillimeterLocalPrecisionAndExactRoundTrip()
    {
        var controller = new WorldOriginController(shiftThreshold: 2000f);
        var listener = new RecordingListener();
        controller.RegisterListener(listener);

        // Travel 1,000,000 km (1e9 m) along X via 500,000 jumps of 2,000 m each.
        const int jumps = 500_000;
        const float step = 2000f;
        Vector3 localFocal = Vector3.Zero;

        for (int i = 0; i < jumps; i++)
        {
            localFocal.X += step;
            bool shifted = controller.TryRecenter(localFocal, out Vector3 delta);
            Assert.True(shifted);
            localFocal += delta;
        }

        Assert.Equal(jumps, controller.ShiftCount);
        Assert.Equal(jumps, listener.CallCount);
        Assert.Equal(1_000_000_000.0, controller.CurrentOrigin.X, precision: 6);
        Assert.True(localFocal.Length() < 1e-4f, $"Expected focal local position near zero, got {localFocal}");

        // Place a small 0.12345 m local detail at 1,000,000 km and verify sub-millimeter local precision & exact global round-trip.
        var detailOffset = new Vector3(0.12345f, -0.54321f, 1.98765f);
        WorldPosition globalPos = WorldPosition.FromLocal(detailOffset, controller.CurrentOrigin);
        Assert.Equal(1_000_000_000.0 + detailOffset.X, globalPos.X, precision: 6);
        Assert.Equal(detailOffset.Y, globalPos.Y, precision: 6);
        Assert.Equal(detailOffset.Z, globalPos.Z, precision: 6);

        Vector3 roundTrippedLocal = globalPos.ToLocal(controller.CurrentOrigin);
        Assert.True(Vector3.Distance(detailOffset, roundTrippedLocal) < 1e-4f,
            $"Expected sub-millimeter local round-trip error (< 1e-4 m), got {Vector3.Distance(detailOffset, roundTrippedLocal)} m.");

        // Verify WorldPosition arithmetic and Distance
        WorldPosition other = globalPos + new Vector3(3f, 4f, 0f);
        Assert.Equal(5.0, WorldPosition.Distance(in globalPos, in other), precision: 9);
        Assert.Equal(25.0, WorldPosition.DistanceSquared(in globalPos, in other), precision: 9);
        WorldPosition diff = other - globalPos;
        Assert.Equal(3.0, diff.X, precision: 9);
        Assert.Equal(4.0, diff.Y, precision: 9);
        Assert.Equal(0.0, diff.Z, precision: 9);

        // Verify UnregisterListener stops callbacks
        Assert.True(controller.UnregisterListener(listener));
        Assert.True(controller.TryRecenter(new Vector3(3000f, 0f, 0f), out _));
        Assert.Equal(jumps, listener.CallCount);
    }

    [Fact]
    public void EntityWorld_ShiftOrigin_PreservesParentChildHierarchyRelativeOffsets()
    {
        using var world = new EntityWorld(maxEntities: 64, space: WorldSpace.Space3D | WorldSpace.Space2D);
        var controller = new WorldOriginController(shiftThreshold: 1024f);
        controller.RegisterListener(world);

        Entity root = world.Spawn("Root", new Transform(new Vector3(2500f, 10f, -1500f), Quaternion.Identity, Vector3.One));
        Entity child = world.Spawn("Child", new Transform(new Vector3(2.5f, 1.25f, -3.75f), Quaternion.Identity, Vector3.One));
        child.SetParent(root);

        // Also test 2D hierarchy
        Entity root2D = world.Spawn("Root2D", new Transform2D(new Vector2(2500f, 10f), 0f, Vector2.One, 0f));
        Entity child2D = world.Spawn("Child2D", new Transform2D(new Vector2(5f, -2f), 0f, Vector2.One, 0f));
        child2D.SetParent(root2D);

        world.PropagateSpatial();

        Vector3 childWorldBefore = child.WorldMatrix.Translation;
        Vector2 child2DWorldBefore = child2D.WorldMatrix2D.Translation;

        bool shifted = controller.TryRecenter(root.Position, out Vector3 delta);
        Assert.True(shifted);
        Assert.Equal(new Vector3(-2500f, -10f, 1500f), delta);

        // Root local position shifts by exact delta (now at origin)
        Assert.True(Vector3.Distance(Vector3.Zero, root.Position) < 1e-5f);
        // Child local offset is completely untouched
        Assert.Equal(new Vector3(2.5f, 1.25f, -3.75f), child.Position);
        // Child world position shifted by exact delta
        Vector3 expectedChildWorld = childWorldBefore + delta;
        Assert.True(Vector3.Distance(expectedChildWorld, child.WorldMatrix.Translation) < 1e-4f);

        // After full PropagateSpatial, child world position remains exact
        world.PropagateSpatial();
        Assert.True(Vector3.Distance(expectedChildWorld, child.WorldMatrix.Translation) < 1e-4f);

        // Verify 2D root & child shifted by (delta.X, delta.Y) while preserving child local offset
        var delta2D = new Vector2(delta.X, delta.Y);
        Assert.True(Vector2.Distance(Vector2.Zero, root2D.Position2D) < 1e-4f);
        Assert.Equal(new Vector2(5f, -2f), child2D.Position2D);
        Assert.True(Vector2.Distance(child2DWorldBefore + delta2D, child2D.WorldMatrix2D.Translation) < 1e-4f);
    }

    [Fact]
    public void ShiftOriginPropagatesDirtyParentsBeforeTranslatingCachedChildren()
    {
        using var world = new EntityWorld(maxEntities: 16, space: WorldSpace.Space3D);
        Entity root = world.Spawn();
        Entity child = world.Spawn();
        child.SetParent(root);
        world.PropagateSpatial();

        root.Position = new Vector3(5, 0, 0);
        world.ShiftOrigin(Vector3.UnitX);
        world.PropagateSpatial();

        Matrix4x4 cachedChild = world.Transforms.ReadOnlyWorldMatrices[child.Id.SlotIndex];
        Matrix4x4 computedChild = world.Transforms.GetWorldMatrix(child.Id.SlotIndex);
        Assert.Equal(6f, cachedChild.Translation.X);
        Assert.Equal(computedChild, cachedChild);
    }

    [Fact]
    public void ShiftOriginAfterPartialRangePreservesDirtyGrandchildPropagation()
    {
        using var world = new EntityWorld(maxEntities: 16, space: WorldSpace.Space3D);
        world.Transforms.EnsureWorldMatricesAllocated(includePreviousMatrices: true);
        Entity root = world.Spawn();
        Entity child = world.Spawn();
        Entity grandchild = world.Spawn();
        child.SetParent(root);
        grandchild.SetParent(child);
        child.Position = Vector3.UnitX;
        grandchild.Position = Vector3.UnitX;
        world.PropagateSpatial();

        root.Position = new Vector3(5, 0, 0);
        world.Transforms.PropagateWorldMatricesRange(root.Id.SlotIndex, root.Id.SlotIndex + 1);
        world.ShiftOrigin(Vector3.UnitX);
        world.PropagateSpatial();

        Matrix4x4 cachedGrandchild = world.Transforms.ReadOnlyWorldMatrices[grandchild.Id.SlotIndex];
        Matrix4x4 computedGrandchild = world.Transforms.GetWorldMatrix(grandchild.Id.SlotIndex);
        Assert.Equal(8f, cachedGrandchild.Translation.X);
        Assert.Equal(computedGrandchild, cachedGrandchild);
        Assert.Equal(1f, GetPreviousWorldMatrix(world.Transforms, root.Id.SlotIndex).Translation.X);
    }

    [Fact]
    public void CameraState_And_RenderScene_ShiftOrigin_PreservesTaaMotionVectorContinuity()
    {
        var scene = new RenderScene(maxInstances: 32);
        scene.Camera = CameraState.CreateDefault(1920, 1080);
        scene.Camera.Position = new Vector3(2050f, 5f, -1024f);
        scene.Camera.Target = new Vector3(2050f, 4f, -1034f);

        // Advance two frames so PreviousViewProjectionMatrix and PreviousUnjitteredViewProjectionMatrix are populated
        scene.Camera.UpdateMatrices(frameIndex: 1, enableJitter: true);
        scene.Camera.UpdateMatrices(frameIndex: 2, enableJitter: true);

        // Add an instance and lights to verify RenderScene.ShiftOrigin shifts them too
        uint instId = scene.AddInstance(
            default(AssetHandle<AibouMesh>),
            default(AssetHandle<AibouMaterial>),
            Matrix4x4.CreateTranslation(2052f, 3f, -1032f));
        scene.PointLights[0] = PointLight.Create(new Vector3(2051f, 6f, -1030f), 10f, Vector3.One);
        scene.PointLightCount = 1;
        scene.SpotLights[0] = SpotLight.Create(new Vector3(2049f, 8f, -1029f), -Vector3.UnitY, 15f, 0.3f, 0.5f, Vector3.One);
        scene.SpotLightCount = 1;

        var staticWorldPoint = new Vector3(2052f, 3f, -1032f);
        Vector2 ndcBefore = ProjectToNdc(staticWorldPoint, scene.Camera.PreviousViewProjectionMatrix);
        Vector2 unjitteredNdcBefore = ProjectToNdc(staticWorldPoint, scene.Camera.PreviousUnjitteredViewProjectionMatrix);

        var shiftDelta = new Vector3(-2048f, 0f, 1024f);
        scene.ShiftOrigin(shiftDelta);

        Vector3 shiftedPoint = staticWorldPoint + shiftDelta;
        Vector2 ndcAfter = ProjectToNdc(shiftedPoint, scene.Camera.PreviousViewProjectionMatrix);
        Vector2 unjitteredNdcAfter = ProjectToNdc(shiftedPoint, scene.Camera.PreviousUnjitteredViewProjectionMatrix);

        Assert.True(Vector2.Distance(ndcBefore, ndcAfter) < 1e-5f,
            $"Expected zero TAA motion-vector spike (< 1e-5 NDC), got {Vector2.Distance(ndcBefore, ndcAfter)}");
        Assert.True(Vector2.Distance(unjitteredNdcBefore, unjitteredNdcAfter) < 1e-5f,
            $"Expected zero unjittered motion-vector spike (< 1e-5 NDC), got {Vector2.Distance(unjitteredNdcBefore, unjitteredNdcAfter)}");

        // Also verify next-frame UpdateMatrices produces near-zero motion vector for the static point (< 1e-4 NDC = < 0.1 px at 1080p)
        scene.Camera.UpdateMatrices(frameIndex: 3, enableJitter: false);
        Vector2 currentUnjitteredNdc = ProjectToNdc(shiftedPoint, scene.Camera.UnjitteredViewProjectionMatrix);
        Vector2 prevUnjitteredNdc = ProjectToNdc(shiftedPoint, scene.Camera.PreviousUnjitteredViewProjectionMatrix);
        Assert.True(Vector2.Distance(currentUnjitteredNdc, prevUnjitteredNdc) < 1e-4f,
            $"Expected near-zero next-frame motion vector (< 1e-4 NDC), got {Vector2.Distance(currentUnjitteredNdc, prevUnjitteredNdc)}");

        // Verify scene instance & lights shifted cleanly
        Assert.True(scene.TryGetInstance(instId, out RenderInstance shiftedInst));
        Assert.True(Vector3.Distance(shiftedPoint, shiftedInst.WorldMatrix.Translation) < 1e-4f);
        Assert.True(Vector3.Distance(shiftedPoint, shiftedInst.PreviousWorldMatrix.Translation) < 1e-4f);
        Assert.True(Vector3.Distance(new Vector3(3f, 6f, -6f), scene.PointLights[0].Position) < 1e-4f);
        Assert.True(Vector3.Distance(new Vector3(1f, 8f, -5f), scene.SpotLights[0].Position) < 1e-4f);
    }

    [Fact]
    public void SpatialInterestGrid_ShiftOrigin_PreservesExactRadiusQueryMembershipAtZeroAllocation()
    {
        var grid = new SpatialInterestGrid(maxObjects: 128, cellSize: 64f);
        for (int i = 0; i < 64; i++)
        {
            grid.UpdatePosition(i, 2000f + (i * 15f), -1000f + ((i % 8) * 20f));
        }

        Span<int> beforeBuf = stackalloc int[128];
        Span<int> afterBuf = stackalloc int[128];

        int beforeCount = grid.QueryRadius(2150f, -940f, 120f, beforeBuf);
        Assert.True(beforeCount > 0);
        int[] expected = beforeBuf[..beforeCount].ToArray();
        Array.Sort(expected);

        const float dx = -2048f;
        const float dz = 1024f;
        grid.ShiftOrigin(dx, dz);

        int afterCount = grid.QueryRadius(2150f + dx, -940f + dz, 120f, afterBuf);
        Assert.Equal(beforeCount, afterCount);
        int[] actual = afterBuf[..afterCount].ToArray();
        Array.Sort(actual);
        Assert.Equal(expected, actual);

        // Verify 0 B steady-state allocation on repeated origin shifts
        bool toggle = false;
        AllocationGate.AssertZeroAllocation(() =>
        {
            toggle = !toggle;
            grid.ShiftOrigin(toggle ? 1024f : -1024f, toggle ? -512f : 512f);
        });
    }

    [Fact]
    public void FloatingOrigin_RecenterAndWorldShift_ZeroSteadyStateAllocations()
    {
        using var world = new EntityWorld(maxEntities: 256, space: WorldSpace.Space3D | WorldSpace.Space2D);
        var controller = new WorldOriginController(shiftThreshold: 2048f);
        controller.RegisterListener(world);

        for (int i = 0; i < 64; i++)
        {
            Entity parent = world.Spawn(null, new Transform(new Vector3(i * 10f, 0f, i * 5f), Quaternion.Identity, Vector3.One));
            Entity child = world.Spawn(null, new Transform(new Vector3(1f, 2f, 3f), Quaternion.Identity, Vector3.One));
            child.SetParent(parent);
        }
        world.PropagateSpatial();

        bool sign = false;
        AllocationGate.AssertZeroAllocation(() =>
        {
            sign = !sign;
            Vector3 focal = sign ? new Vector3(2048f, 0f, 0f) : new Vector3(-2048f, 0f, 0f);
            controller.TryRecenter(focal, out _);
        });
    }

    private static Vector2 ProjectToNdc(Vector3 worldPos, in Matrix4x4 viewProj)
    {
        Vector4 clip = Vector4.Transform(new Vector4(worldPos, 1f), viewProj);
        return new Vector2(clip.X / clip.W, clip.Y / clip.W);
    }

    private static Matrix4x4 GetPreviousWorldMatrix(TransformStorage transforms, int slot)
    {
        var field = typeof(TransformStorage).GetField(
            "_previousWorldMatrices",
            BindingFlags.Instance | BindingFlags.NonPublic);
        var matrices = (Matrix4x4[]?)field?.GetValue(transforms);
        Assert.NotNull(matrices);
        return matrices![slot];
    }
}
