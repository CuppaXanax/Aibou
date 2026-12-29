using System.Text;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Drawing;
using Aibou.Drawing.Software;
using Aibou.Platform;
using Aibou.Rendering;
using Aibou.Surfaces;
using PocketDesk;
using Xunit;

namespace Aibou.PocketDesk.UnitTests;

public sealed class PocketDeskDropTests
{
    [Theory]
    [InlineData("game.gb")]
    [InlineData("game.GBC")]
    public void DragEnterAndOver_AcceptSupportedRomItems(string name)
    {
        using var host = AibouHostBuilder.Create().UseSoftwareDrawing().Build();
        var hover = new List<bool>();
        using var target = new CartridgeDropTarget(
            CreateImporter(host),
            _ => { },
            hover.Add);
        using var offer = CreateOffer(CreateItem(name, [], 0));

        Assert.Equal(DropEffect.Copy, target.OnDragEnter(default, offer));
        Assert.True(target.IsHoveringValidRom);
        Assert.Equal(DropEffect.Copy, target.OnDragOver(default, offer));
        target.OnDragLeave();

        Assert.False(target.IsHoveringValidRom);
        Assert.Equal(new[] { true, false }, hover);
    }

    [Theory]
    [InlineData("image.png", 0)]
    [InlineData("notes.txt", 0)]
    [InlineData("large.gb", CartridgeDropTarget.MaxRomBytes + 1)]
    public void DragEnterAndOver_RejectUnsupportedOrOversizeItems(string name, long length)
    {
        using var host = AibouHostBuilder.Create().UseSoftwareDrawing().Build();
        using var target = new CartridgeDropTarget(CreateImporter(host), _ => { });
        using var offer = CreateOffer(CreateItem(name, [], length));

        Assert.Equal(DropEffect.None, target.OnDragEnter(default, offer));
        Assert.Equal(DropEffect.None, target.OnDragOver(default, offer));
        Assert.False(target.IsHoveringValidRom);
    }

    [Theory]
    [InlineData("valid.gb")]
    [InlineData("valid.GBC")]
    public async Task Drop_ImportsAndQueuesValidRom(string name)
    {
        using var host = AibouHostBuilder.Create().UseSoftwareDrawing().Build();
        var queued = new TaskCompletionSource<Cartridge>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var target = new CartridgeDropTarget(CreateImporter(host), cart => queued.TrySetResult(cart));
        using var offer = CreateOffer(CreateItem(name, CreateRom()));

        target.OnDrop(default, offer);
        Cartridge cartridge = await queued.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("DROP TEST", cartridge.Title);
        Assert.Equal(0, cartridge.Type);
        Assert.Equal(32 * 1024, cartridge.Rom.Length);
    }

    [Fact]
    public async Task Drop_RejectsOversizeStreamWithoutQueueingGuestCartridge()
    {
        using var host = AibouHostBuilder.Create().UseSoftwareDrawing().Build();
        var queue = new List<Cartridge>();
        var status = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var target = new CartridgeDropTarget(CreateImporter(host), queue.Add, status: message => status.TrySetResult(message));
        using var offer = CreateOffer(new StreamDataItem(
            "huge.gb",
            "application/octet-stream",
            null,
            _ => ValueTask.FromResult<Stream>(new OversizeRomStream(CartridgeDropTarget.MaxRomBytes + 1))));

        target.OnDrop(default, offer);
        string message = await status.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Contains("8 MiB", message);
        Assert.Empty(queue);
    }

    [Fact]
    public async Task Drop_RejectsCorruptHeaderWithoutQueueingGuestCartridge()
    {
        using var host = AibouHostBuilder.Create().UseSoftwareDrawing().Build();
        var queue = new List<Cartridge>();
        var status = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var target = new CartridgeDropTarget(CreateImporter(host), queue.Add, status: message => status.TrySetResult(message));
        using var offer = CreateOffer(CreateItem("broken.gb", CreateRom(corruptChecksum: true)));

        target.OnDrop(default, offer);
        string message = await status.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Contains("checksum", message);
        Assert.Empty(queue);
    }

    [Fact]
    public async Task Drop_RejectsUnsupportedMapperWithoutQueueingGuestCartridge()
    {
        using var host = AibouHostBuilder.Create().UseSoftwareDrawing().Build();
        var queue = new List<Cartridge>();
        var status = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var target = new CartridgeDropTarget(CreateImporter(host), queue.Add, status: message => status.TrySetResult(message));
        using var offer = CreateOffer(CreateItem("unsupported.gb", CreateRom(mapper: 0x04)));

        target.OnDrop(default, offer);
        string message = await status.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Contains("Unsupported cartridge type", message);
        Assert.Empty(queue);
    }

    [Fact]
    public void ReplacedCartridgeAssembly_ReleasesRenderInstancesAndOwnedResourcesOnce()
    {
        var scene = new RenderScene(4);
        uint id = scene.AddInstance(default, default, System.Numerics.Matrix4x4.Identity);
        var assembly = new Assembly(scene);
        var material = new AssetHandle<AibouMaterial>(17);
        var surface = new SurfaceId(19);
        assembly.Add(id, System.Numerics.Matrix4x4.Identity, material);
        assembly.AddSurface(surface);
        var releasedMaterials = new List<AssetHandle<AibouMaterial>>();
        var releasedSurfaces = new List<SurfaceId>();

        void Release()
        {
            assembly.Dispose(instance => scene.RemoveInstance(instance), releasedMaterials.Add, releasedSurfaces.Add);
        }
        Release();
        Release();

        Assert.False(scene.TryGetInstance(id, out _));
        Assert.Equal(new[] { material }, releasedMaterials);
        Assert.Equal(new[] { surface }, releasedSurfaces);
    }

    private static GameBoyCartridgeImporter CreateImporter(IAibouHost host) =>
        new(host.Services.GetRequiredService<IDrawingSurfaceFactory>());

    private static IDataItem CreateItem(string name, byte[] bytes, long? length = null) =>
        new StreamDataItem(
            name,
            "application/octet-stream",
            length ?? bytes.LongLength,
            _ => ValueTask.FromResult<Stream>(new MemoryStream(bytes, writable: false)));

    private static MemoryDataOffer CreateOffer(params IDataItem[] items) => new(items);

    private static byte[] CreateRom(bool corruptChecksum = false, byte mapper = 0)
    {
        var rom = new byte[32 * 1024];
        Encoding.ASCII.GetBytes("DROP TEST").CopyTo(rom, 0x134);
        rom[0x147] = mapper;
        rom[0x148] = 0;
        rom[0x149] = 0;
        byte checksum = 0;
        for (int i = 0x134; i <= 0x14c; i++)
        {
            checksum = unchecked((byte)(checksum - rom[i] - 1));
        }
        rom[0x14d] = corruptChecksum ? unchecked((byte)(checksum + 1)) : checksum;
        return rom;
    }

    private sealed class OversizeRomStream(long length) : Stream
    {
        private long _position;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => _position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            int count = (int)Math.Min(buffer.Length, length - _position);
            buffer[..count].Clear();
            _position += count;
            return count;
        }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(Read(buffer.Span));
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
