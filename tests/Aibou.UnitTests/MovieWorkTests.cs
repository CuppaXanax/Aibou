using Aibou.Cinematics.Movie;
using Xunit;

namespace Aibou.UnitTests;

public sealed class MovieWorkTests
{
    [Fact]
    public void WorkersCanRaceToPublishTheSameTile()
    {
        using var directory = new TemporaryDirectory();
        var workers = Enumerable.Range(0, 4).AsParallel()
            .Select(_ => new MovieWorkQueue(directory.Path, "shared", 7, 4, 1, 4)).ToArray();
        Parallel.ForEach(workers, worker => worker.Publish(worker.Items[0], [42, 73]));
        Assert.All(workers, worker => Assert.Equal(new byte[] { 42, 73 }, worker.Read(worker.Items[0])));
        Assert.Empty(Directory.GetFiles(directory.Path, "*.tmp"));
    }

    [Fact]
    public void Items_AreDeterministicAndCoverPartialTilesAcrossFrames()
    {
        using var directory = new TemporaryDirectory();
        var firstQueue = new MovieWorkQueue(directory.Path, "scene-v1", width: 5, height: 3, frameCount: 2, tileSize: 2);
        var secondQueue = new MovieWorkQueue(directory.Path, "scene-v1", width: 5, height: 3, frameCount: 2, tileSize: 2);

        Assert.Equal(firstQueue.Items, secondQueue.Items);
        Assert.Equal(12, firstQueue.Items.Count);
        Assert.Equal(new MovieWorkItem(0, 0, 0, 2, 2, 0), firstQueue.Items[0]);
        Assert.Equal(new MovieWorkItem(0, 4, 0, 1, 2, 2), firstQueue.Items[2]);
        Assert.Equal(new MovieWorkItem(0, 0, 2, 2, 1, 3), firstQueue.Items[3]);
        Assert.Equal(new MovieWorkItem(1, 4, 2, 1, 1, 11), firstQueue.Items[11]);
    }

    [Fact]
    public void PublishedItems_CanBeReadAfterReopeningQueue()
    {
        using var directory = new TemporaryDirectory();
        var queue = new MovieWorkQueue(directory.Path, "scene-v1", width: 3, height: 2, frameCount: 1, tileSize: 2);
        MovieWorkItem item = queue.Items[1];
        byte[] expected = [1, 3, 5, 7, 9];

        queue.Publish(item, expected);
        var resumed = new MovieWorkQueue(directory.Path, "scene-v1", width: 3, height: 2, frameCount: 1, tileSize: 2);

        Assert.True(resumed.IsComplete(item));
        Assert.Equal(expected, resumed.Read(item));
    }

    [Fact]
    public void JobIdentityMismatch_IsRejected()
    {
        using var directory = new TemporaryDirectory();
        _ = new MovieWorkQueue(directory.Path, "scene-v1", width: 3, height: 2, frameCount: 1, tileSize: 2);

        Assert.Throws<InvalidOperationException>(() =>
            new MovieWorkQueue(directory.Path, "scene-v2", width: 3, height: 2, frameCount: 1, tileSize: 2));
        Assert.Throws<InvalidOperationException>(() =>
            new MovieWorkQueue(directory.Path, "scene-v1", width: 4, height: 2, frameCount: 1, tileSize: 2));
    }

    [Fact]
    public void CorruptItem_IsNotCompleteAndCanBeRepublished()
    {
        using var directory = new TemporaryDirectory();
        var queue = new MovieWorkQueue(directory.Path, "scene-v1", width: 2, height: 2, frameCount: 1, tileSize: 2);
        MovieWorkItem item = queue.Items[0];
        byte[] expected = [2, 4, 6];
        queue.Publish(item, expected);
        string itemPath = System.IO.Path.Combine(directory.Path, "item_0000000000.bin");

        byte[] corrupted = File.ReadAllBytes(itemPath);
        corrupted[^1] ^= 0x80;
        File.WriteAllBytes(itemPath, corrupted);

        Assert.False(queue.IsComplete(item));
        Assert.Throws<InvalidDataException>(() => queue.Read(item));
        queue.Publish(item, expected);
        Assert.True(queue.IsComplete(item));
        Assert.Equal(expected, queue.Read(item));
    }

    [Fact]
    public void QueueRejectsItemsNotInItsPartition()
    {
        using var directory = new TemporaryDirectory();
        var queue = new MovieWorkQueue(directory.Path, "scene-v1", width: 2, height: 2, frameCount: 1, tileSize: 2);
        MovieWorkItem forged = queue.Items[0] with { Width = 1 };

        Assert.Throws<ArgumentException>(() => queue.IsComplete(forged));
        Assert.Throws<ArgumentException>(() => queue.Publish(forged, []));
        Assert.Throws<ArgumentException>(() => queue.Read(forged));
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"movie-work-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
