namespace Aibou.Rendering.Outdoors.PCG;

internal sealed class PCGSpawnedInstances(RenderScene scene, uint[] ids, int count) : IPCGSpawnBatch
{
    private RenderScene? _scene = scene;

    public void Evict()
    {
        RenderScene? target = Interlocked.Exchange(ref _scene, null);
        if (target is null)
        {
            return;
        }

        for (int i = 0; i < count; i++)
        {
            target.RemoveInstance(ids[i]);
        }
    }

    public void Dispose() => Evict();
}
