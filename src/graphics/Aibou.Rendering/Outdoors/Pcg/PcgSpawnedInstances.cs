namespace Aibou.Rendering.Outdoors.Pcg;

internal sealed class PcgSpawnedInstances(RenderScene scene, uint[] ids, int count) : IPcgSpawnBatch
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
