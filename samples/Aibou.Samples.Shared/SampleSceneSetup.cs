using System.Numerics;
using Aibou.World;
using Aibou.World.Components;

namespace Aibou.Samples.Shared;

/// <summary>
/// Platform-neutral scene, camera, and world setup helpers shared by native and browser sample hosts.
/// </summary>
public static class SampleSceneSetup
{
    public static Entity SpawnDefaultCameraAndSun(EntityWorld world)
    {
        var camera = world.Spawn("MainCamera");
        camera.Set(CameraData.CreatePrimary());

        var sun = world.Spawn("SunLight");
        sun.Set(DirectionalLightData.CreateDefault());

        return camera;
    }

    public static SwarmSimulationSystem AttachSwarm(EntityWorld world)
    {
        var swarm = new SwarmSimulationSystem();
        world.AddSystem(swarm);
        swarm.SpawnSwarm(world);
        return swarm;
    }

    public static Vector3 ComputeOrbitCameraPosition(
        Vector3 target,
        float yaw,
        float pitch,
        float distance,
        float verticalOffset = 0f)
    {
        float cosPitch = MathF.Cos(pitch);
        return target + new Vector3(
            MathF.Sin(yaw) * cosPitch * distance,
            MathF.Sin(pitch) * distance + verticalOffset,
            MathF.Cos(yaw) * cosPitch * distance);
    }
}
