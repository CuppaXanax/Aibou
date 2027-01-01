namespace Aibou.Content.Cooking;

// A parameterless builder can borrow free cooker slots instead of opening a second pool.
internal static class ModelWork
{
    internal static readonly AsyncLocal<Action<int, Action<int>>?> Scheduler = new();

    internal static void For(int count, int workers, Action<int> body)
    {
        if (Scheduler.Value is not { } schedule)
        {
            Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = workers }, body);
            return;
        }
        if (workers == -1 || workers >= count)
        {
            schedule(count, body);
            return;
        }
        ArgumentOutOfRangeException.ThrowIfLessThan(workers, 1);
        schedule(workers, lane =>
        {
            for (int i = lane; i < count; i += workers)
            {
                body(i);
            }
        });
    }
}
