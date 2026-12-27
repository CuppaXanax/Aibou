using System.Numerics;
using Aibou.Platform;
using Aibou.Platform.Web;
using Xunit;

namespace Aibou.UnitTests;

public sealed class DataTransferTests
{
    [Fact]
    public async Task MemoryOffer_FiltersFormatsAndRevokesItemsOnDispose()
    {
        var item = new StreamDataItem(
            "sample.txt",
            "text/plain",
            4,
            _ => ValueTask.FromResult<Stream>(new MemoryStream([1, 2, 3, 4], writable: false)));
        var offer = new MemoryDataOffer(
            [item],
            [new KeyValuePair<string, ReadOnlyMemory<byte>>("Text/Plain", new byte[] { 9, 8 })]);

        Assert.True(offer.ContainsFormat("text/plain"));
        Assert.False(offer.ContainsFormat("image/png"));
        await using (Stream? stream = await offer.TryOpenFormatAsync("text/plain"))
        {
            Assert.NotNull(stream);
            Assert.Equal(new byte[] { 9, 8 }, await ReadAllAsync(stream!));
        }
        Assert.Null(await offer.TryOpenFormatAsync("image/png"));
        IDataItem retainedItem = Assert.Single(offer.Items);
        offer.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
            await retainedItem.OpenReadAsync());
        Assert.Throws<ObjectDisposedException>(() => offer.ContainsFormat("text/plain"));
    }

    [Theory]
    [InlineData(DropEffect.None, false)]
    [InlineData(DropEffect.Copy, true)]
    [InlineData(DropEffect.Move, true)]
    [InlineData(DropEffect.Link, true)]
    public void DropEffect_ControlsDropAcceptance(DropEffect effect, bool accepted)
    {
        using var window = new WebCanvasWindow(new WindowOptions(), new WebInputState());
        var target = new RecordingDropTarget(effect);
        window.DropTarget = target;
        Assert.Equal((int)effect, window.NotifyDragEnter(12, 34));
        window.BeginDrop();
        window.AddDropItem("a.txt", "text/plain", [1]);
        window.CompleteDrop(12, 34, (int)effect);

        Assert.Equal(new[] { "enter" }, target.Events);
        window.PumpEvents();

        Assert.Equal(accepted ? new[] { "enter", "drop" } : new[] { "enter" }, target.Events);
        if (accepted)
        {
            Assert.Equal(new Vector2(12, 34), target.DropPosition);
        }
    }

    [Fact]
    public async Task DropDispatch_IsQueuedUntilPumpAndPreservesOrderAndItems()
    {
        using var window = new WebCanvasWindow(new WindowOptions(), new WebInputState());
        var target = new RecordingDropTarget(DropEffect.Copy);
        window.DropTarget = target;
        Assert.Equal((int)DropEffect.Copy, window.NotifyDragEnter(5, 7));
        await Task.Run(() =>
        {
            window.BeginDrop();
            window.AddDropItem("one.txt", "text/plain", [1, 2]);
            window.AddDropItem("two.json", "application/json", [3, 4, 5]);
            window.CompleteDrop(5, 7, (int)DropEffect.Copy);
        });

        Assert.Equal(new[] { "enter" }, target.Events);
        int gameThread = Environment.CurrentManagedThreadId;
        window.PumpEvents();

        Assert.Equal(new[] { "enter", "drop" }, target.Events);
        Assert.Equal(gameThread, target.DispatchThread);
        Assert.Equal(new[] { "one.txt", "two.json" }, target.ItemNames);
        Assert.Equal(2, target.ItemCount);
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream)
    {
        using var destination = new MemoryStream();
        await stream.CopyToAsync(destination);
        return destination.ToArray();
    }

    private sealed class RecordingDropTarget(DropEffect effect) : IDropTarget
    {
        public List<string> Events { get; } = [];
        public Vector2 DropPosition { get; private set; }
        public int DispatchThread { get; private set; }
        public string[] ItemNames { get; private set; } = [];
        public int ItemCount { get; private set; }

        public DropEffect OnDragEnter(Vector2 position, IDataOffer offer)
        {
            Events.Add("enter");
            DispatchThread = Environment.CurrentManagedThreadId;
            return effect;
        }

        public DropEffect OnDragOver(Vector2 position, IDataOffer offer) => effect;
        public void OnDragLeave() => Events.Add("leave");

        public void OnDrop(Vector2 position, IDataOffer offer)
        {
            Events.Add("drop");
            DropPosition = position;
            DispatchThread = Environment.CurrentManagedThreadId;
            ItemCount = offer.Items.Count;
            ItemNames = offer.Items.Select(item => item.Name).ToArray();
        }
    }
}
