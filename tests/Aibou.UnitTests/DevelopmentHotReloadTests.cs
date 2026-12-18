using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using Aibou.Content;
using Aibou.Content.Assets;
using Aibou.Core.Hosting;
using Aibou.Core.Memory;
using Aibou.Core.Reload;
using Aibou.Development;
using Xunit;

namespace Aibou.UnitTests;

[Collection("AllocationGate")]
public sealed class DevelopmentHotReloadTests
{
    [Fact]
    public void ReloadPump_EmitsMetricsAndActivityForChanges()
    {
        long changeCount = 0;
        int durationSamples = 0;
        int activityCount = 0;
        using var meterListener = new MeterListener();
        meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == "Aibou.Development")
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        meterListener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            if (instrument.Name == "aibou.development.reload.change")
            {
                changeCount += measurement;
            }
        });
        meterListener.SetMeasurementEventCallback<double>((instrument, _, _, _) =>
        {
            if (instrument.Name == "aibou.development.reload.duration")
            {
                durationSamples++;
            }
        });
        meterListener.Start();

        using var activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Aibou.Development",
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStarted = _ => activityCount++
        };
        ActivitySource.AddActivityListener(activityListener);

        var source = new SingleChangeSource(new AssetChange(AssetKind.Code, 1, 1));
        var middleware = new ReloadPumpMiddleware([source]);
        using var arena = new LinearArena(1024);
        middleware.Invoke(new FrameContext(arena), static _ => { });

        Assert.True(changeCount >= 1);
        Assert.True(durationSamples >= 1);
        Assert.True(activityCount >= 1);
    }

    [Fact]
    public void ReloadPump_DoesNotMarkAmbientActivityWhenReloadActivityIsDisabled()
    {
        using var contentManager = new ContentManager(
            new ContentSystemOptions { MaxAssetBytes = 1 }, new MemoryBudgetTracker());
        Exception? failure = null;
        var source = new SingleChangeSource(
            new AssetChange(AssetKind.Texture, 1, 1, "textures/failure.png", new byte[2]));
        var middleware = new ReloadPumpMiddleware([source], contentManager, onError: ex => failure = ex);
        using var arena = new LinearArena(1024);
        using var ambient = new Activity("unrelated");
        ambient.Start();

        middleware.Invoke(new FrameContext(arena), static _ => { });

        Assert.IsType<InvalidDataException>(failure);
        Assert.Equal(ActivityStatusCode.Unset, ambient.Status);
        Assert.Null(ambient.GetTagItem("exception.type"));
    }

    private sealed class SingleChangeSource(AssetChange change) : IChangeSource
    {
        private bool _emitted;

        public void DrainChanges(Action<AssetChange> onChange)
        {
            if (_emitted)
            {
                return;
            }

            _emitted = true;
            onChange(change);
        }
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _timestamp;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Volatile.Read(ref _timestamp);

        public void Advance(TimeSpan elapsed) =>
            Interlocked.Add(ref _timestamp, elapsed.Ticks);
    }

    [Fact]
    public void DevelopmentHotReloadOptions_RejectInvalidValuesBeforeRegistration()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new DevelopmentHotReloadOptions
        {
            DebounceWindow = TimeSpan.Zero
        }.Validate());
        Assert.Throws<ArgumentOutOfRangeException>(() => new DevelopmentHotReloadOptions
        {
            RemoteReconnectDelay = TimeSpan.Zero
        }.Validate());
        Assert.Throws<ArgumentException>(() => new DevelopmentHotReloadOptions
        {
            RemoteEndpoint = new Uri("http://localhost:5179/")
        }.Validate());
    }

    [Fact]
    public async Task DevelopmentHost_ReloadsLooseMaterialThroughOriginalHandle()
    {
        var root = Directory.CreateTempSubdirectory("aibou-paint-");
        try
        {
            const string uri = "Player.aiboumat";
            string path = Path.Combine(root.FullName, uri);
            await File.WriteAllTextAsync(path, """{"template":"Aibou/Unlit","params":{"baseColor":[1,0,0,1]}}""");
            using var host = AibouHostBuilder.Create()
                .AddDevelopmentHotReload()
                .AddContentSystem(options => options.ContentRoot = root.FullName)
                .Build();
            host.Start();
            var content = host.Services.GetRequiredService<IContentManager>();
            var paint = await content.LoadMaterialAsync(uri);
            uint version = content.GetMaterialVersion(paint);

            await File.WriteAllTextAsync(path, """{"template":"Aibou/Unlit","params":{"baseColor":[0,1,0,1]}}""");
            var timer = Stopwatch.StartNew();
            while (content.GetMaterialVersion(paint) == version && timer.Elapsed < TimeSpan.FromSeconds(5))
            {
                await Task.Delay(25);
                host.Tick(1.0 / 60);
            }

            Assert.True(content.GetMaterialVersion(paint) > version);
            Assert.True(content.TryGetMaterial(paint, out var updated));
            Assert.NotNull(updated);
            Assert.Equal(new System.Numerics.Vector4(0, 1, 0, 1), updated.GetVector(MaterialParameterNames.BaseColor));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task FileSystemChangeSource_DebouncesBurstAndTempRename_IntoSingleAssetChange()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "aibou-fs-reload-" + Guid.NewGuid().ToString("N"));
        string texturesDir = Path.Combine(tempRoot, "textures");
        Directory.CreateDirectory(texturesDir);

        try
        {
            using var source = new FileSystemChangeSource(tempRoot, debounceWindow: TimeSpan.FromMilliseconds(80));
            Assert.True(source.IsWatching);

            string targetPath = Path.Combine(texturesDir, "albedo.png");
            string tempSavePath = Path.Combine(texturesDir, "albedo.png.tmp");

            // Simulate an editor burst: rapid writes + temp-file write and atomic rename.
            await File.WriteAllBytesAsync(targetPath, [1, 2, 3, 4]);
            await File.WriteAllBytesAsync(targetPath, [5, 6, 7, 8]);
            await File.WriteAllBytesAsync(tempSavePath, [9, 10, 11, 12]);
            File.Move(tempSavePath, targetPath, overwrite: true);

            // Drain after debounce window elapses; all burst events must collapse into exactly one AssetChange.
            var changes = new List<AssetChange>();
            var sw = Stopwatch.StartNew();
            while (changes.Count == 0 && sw.Elapsed < TimeSpan.FromSeconds(5))
            {
                await Task.Delay(25);
                source.DrainChanges(c => changes.Add(c));
            }

            // Give any stray trailing OS event a moment to settle and confirm no duplicate fires.
            await Task.Delay(120);
            source.DrainChanges(c => changes.Add(c));

            Assert.Single(changes);
            Assert.Equal(AssetKind.Texture, changes[0].Kind);
            Assert.Equal("textures/albedo.png", changes[0].Uri);

            // Verify zero allocations when idle.
            Action<AssetChange> noop = static _ => { };
            AllocationGate.AssertZeroAllocation(() => source.DrainChanges(noop));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void FileSystemChangeSource_InfersAssetKinds_AndHandlesMissingDirectoryGracefully()
    {
        Assert.Equal(AssetKind.Texture, FileSystemChangeSource.InferAssetKind("textures/hero.png"));
        Assert.Equal(AssetKind.Texture, FileSystemChangeSource.InferAssetKind("textures/hero.jpg"));
        Assert.Equal(AssetKind.Texture, FileSystemChangeSource.InferAssetKind("textures/hero.tga"));
        Assert.Equal(AssetKind.Material, FileSystemChangeSource.InferAssetKind("materials/skin.aiboumat"));
        Assert.Equal(AssetKind.Material, FileSystemChangeSource.InferAssetKind("materials/skin.json"));
        Assert.Equal(AssetKind.Model, FileSystemChangeSource.InferAssetKind("models/avatar.glb"));
        Assert.Equal(AssetKind.Model, FileSystemChangeSource.InferAssetKind("models/avatar.gltf"));
        Assert.Equal(AssetKind.Model, FileSystemChangeSource.InferAssetKind("models/avatar.vrm"));
        Assert.Equal(AssetKind.Model, FileSystemChangeSource.InferAssetKind("models/avatar.pmx"));
        Assert.Equal(AssetKind.Audio, FileSystemChangeSource.InferAssetKind("audio/bgm.wav"));
        Assert.Equal(AssetKind.Audio, FileSystemChangeSource.InferAssetKind("audio/sfx.ogg"));
        Assert.Equal(AssetKind.Level, FileSystemChangeSource.InferAssetKind("levels/stage01.aiboulvl"));
        Assert.Equal(AssetKind.None, FileSystemChangeSource.InferAssetKind("textures/albedo.png.tmp"));

        using var missing = new FileSystemChangeSource(Path.Combine(Path.GetTempPath(), "aibou-nonexistent-" + Guid.NewGuid().ToString("N")));
        Assert.False(missing.IsWatching);
        int count = 0;
        missing.DrainChanges(_ => count++);
        Assert.Equal(0, count);
    }

    [Fact]
    public async Task FileSystemChangeSource_UsesInjectedTimeProviderForDebounce()
    {
        string tempRoot = Path.Combine(Environment.CurrentDirectory, "artifacts", "aibou-clock-reload-" + Guid.NewGuid().ToString("N"));
        string texturesDir = Path.Combine(tempRoot, "textures");
        Directory.CreateDirectory(texturesDir);

        try
        {
            var clock = new ManualTimeProvider();
            using var source = new FileSystemChangeSource(
                tempRoot,
                debounceWindow: TimeSpan.FromSeconds(1),
                timeProvider: clock);
            string path = Path.Combine(texturesDir, "clock.png");
            await File.WriteAllBytesAsync(path, [1, 2, 3]);
            await Task.Delay(150);

            var changes = new List<AssetChange>();
            source.DrainChanges(changes.Add);
            Assert.Empty(changes);

            clock.Advance(TimeSpan.FromSeconds(1));
            source.DrainChanges(changes.Add);
            Assert.Single(changes);
            Assert.Equal("textures/clock.png", changes[0].Uri);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void MetadataUpdateChangeSource_IncrementsCodeEpoch_AndDrainsAssetKindCode()
    {
        var source = new MetadataUpdateChangeSource();
        long epochBefore = MetadataUpdateChangeSource.CodeEpoch;

        // Idle drain emits nothing and allocates 0 B.
        var drained = new List<AssetChange>();
        source.DrainChanges(c => drained.Add(c));
        Assert.Empty(drained);

        Action<AssetChange> noop = static _ => { };
        AllocationGate.AssertZeroAllocation(() => source.DrainChanges(noop));

        MetadataUpdateChangeSource.ClearCache(null);
        MetadataUpdateChangeSource.UpdateApplication(null);

        long epochAfter = MetadataUpdateChangeSource.CodeEpoch;
        Assert.Equal(epochBefore + 1, epochAfter);

        source.DrainChanges(c => drained.Add(c));
        Assert.Single(drained);
        Assert.Equal(AssetKind.Code, drained[0].Kind);
        Assert.Equal(unchecked((uint)epochAfter), drained[0].AssetId);
        Assert.Equal(unchecked((uint)epochAfter), drained[0].Version);

        // Subsequent drain without another update emits nothing.
        drained.Clear();
        source.DrainChanges(c => drained.Add(c));
        Assert.Empty(drained);
    }

    [Fact]
    public void RemoteAssetRelayProtocol_BinaryRoundTrip_PreservesKindUriAndPayload()
    {
        byte[] payload = [0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x02, 0x03];
        byte[] frame = RemoteAssetRelayProtocol.Encode(AssetKind.Texture, "textures/hero/albedo.png", payload);

        Assert.True(RemoteAssetRelayProtocol.TryDecode(frame, out AssetKind kind, out string uri, out ReadOnlyMemory<byte> decoded));
        Assert.Equal(AssetKind.Texture, kind);
        Assert.Equal("textures/hero/albedo.png", uri);
        Assert.Equal(payload, decoded.ToArray());

        // Truncated or malformed frames are rejected safely.
        Assert.False(RemoteAssetRelayProtocol.TryDecode(frame.AsMemory(0, 4), out _, out _, out _));
        Assert.False(RemoteAssetRelayProtocol.TryDecode(frame.AsMemory(0, frame.Length - 1), out _, out _, out _));

        byte[] invalidKind = (byte[])frame.Clone();
        invalidKind[0] = 0xFF;
        Assert.False(RemoteAssetRelayProtocol.TryDecode(invalidKind, out _, out _, out _));
    }

    [Fact]
    [Trait(TestCategory.Name, TestCategory.Network)]
    public async Task RemoteAssetPushServer_ToRemoteChangeSource_EndToEndLoopback_ReloadsContentManager()
    {
        int port = GetFreeLoopbackPort();
        string httpPrefix = $"http://localhost:{port}/aibou-reload/";
        var wsUri = new Uri($"ws://localhost:{port}/aibou-reload/");

        byte[] texV1 = CreateMinimalBmpRgba(2, 2, 255, 0, 0, 255);
        byte[] texV2 = CreateMinimalBmpRgba(2, 2, 0, 0, 255, 255);

        var provider = new InMemoryContentProvider();
        provider.Set("textures/remote_tile.bmp", texV1);

        using var content = new ContentManager(new ContentSystemOptions(), new MemoryBudgetTracker());
        content.RegisterProvider(provider);

        AssetHandle<AibouTexture> handle = await content.LoadTextureAsync("textures/remote_tile.bmp");
        Assert.Equal(1u, content.GetTextureVersion(handle));

        using var server = new RemoteAssetPushServer(contentRoot: null, prefix: httpPrefix);
        server.Start();
        Assert.True(server.IsListening);

        using var remoteSource = new RemoteChangeSource(wsUri, reconnectDelay: TimeSpan.FromMilliseconds(50));
        remoteSource.Start();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await remoteSource.WaitForConnectedAsync(cts.Token);

        // Wait until the server registers the accepted client.
        var sw = Stopwatch.StartNew();
        while (server.ConnectedClientCount == 0 && sw.Elapsed < TimeSpan.FromSeconds(5))
        {
            await Task.Delay(10, cts.Token);
        }

        Assert.Equal(1, server.ConnectedClientCount);

        int pushedCount = await server.PushAssetAsync(AssetKind.Texture, "textures/remote_tile.bmp", texV2, cts.Token);
        Assert.Equal(1, pushedCount);

        var received = new List<AssetChange>();
        sw.Restart();
        while (received.Count == 0 && sw.Elapsed < TimeSpan.FromSeconds(5))
        {
            await Task.Delay(10, cts.Token);
            remoteSource.DrainChanges(c => received.Add(c));
        }

        Assert.Single(received);
        Assert.Equal(AssetKind.Texture, received[0].Kind);
        Assert.Equal("textures/remote_tile.bmp", received[0].Uri);
        Assert.True(received[0].Payload.HasValue);

        bool staged = await content.ReloadFromBytesAsync(received[0].Uri!, received[0].Payload!.Value, cts.Token);
        Assert.True(staged);
        int committed = content.CommitReloads();
        Assert.Equal(1, committed);
        Assert.Equal(2u, content.GetTextureVersion(handle));
        Assert.True(content.TryGetTexture(handle, out AibouTexture? reloaded));
        Assert.NotNull(reloaded);
        Assert.Equal((byte)0, reloaded!.RgbaPixels[0]);
        Assert.Equal((byte)0, reloaded.RgbaPixels[1]);
        Assert.Equal((byte)255, reloaded.RgbaPixels[2]);
    }

    [Fact]
    public async Task RemoteChangeSource_DisposeCancelsPendingConnectionWait()
    {
        await using var source = new RemoteChangeSource(new Uri("ws://localhost:12345/"));
        Task waiting = source.WaitForConnectedAsync();
        await source.DisposeAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Throws<ObjectDisposedException>(source.Start);
    }

    [Fact]
    public async Task RemoteChangeSource_DisposeAsyncAwaitsReceiveLoop()
    {
        var source = new RemoteChangeSource(new Uri("ws://127.0.0.1:1/aibou-reload/"));
        source.Start();

        await source.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Throws<ObjectDisposedException>(source.Start);
    }

    [Fact]
    [Trait(TestCategory.Name, TestCategory.Network)]
    public async Task RemoteAssetPushServer_DisposeAsyncAwaitsServerLoops()
    {
        int port = GetFreeLoopbackPort();
        using var server = new RemoteAssetPushServer(prefix: $"http://localhost:{port}/aibou-reload/");
        using var client = new ClientWebSocket();
        server.Start();
        Assert.True(server.IsListening);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await client.ConnectAsync(new Uri($"ws://localhost:{port}/aibou-reload/"), timeout.Token);
        while (server.ConnectedClientCount == 0)
        {
            await Task.Delay(10, timeout.Token);
        }

        await server.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(server.IsListening);
        Assert.Equal(0, server.ConnectedClientCount);
    }

    [Fact]
    [Trait(TestCategory.Name, TestCategory.Network)]
    public async Task RemoteAssetPushServer_RecordsServerActivitiesForHandshakeOutcomes()
    {
        var activities = new ConcurrentQueue<(ActivityKind Kind, ActivityStatusCode Status, string? Outcome, int? HttpStatus)>();
        using var activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Aibou.Development",
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                int? status = activity.GetTagItem("http.response.status_code") is int code ? code : null;
                activities.Enqueue((
                    activity.Kind,
                    activity.Status,
                    activity.GetTagItem("aibou.handshake.outcome") as string,
                    status));
            }
        };
        ActivitySource.AddActivityListener(activityListener);

        int port = GetFreeLoopbackPort();
        using var server = new RemoteAssetPushServer(prefix: $"http://localhost:{port}/aibou-reload/");
        server.Start();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using (var websocket = new ClientWebSocket())
        {
            await websocket.ConnectAsync(new Uri($"ws://localhost:{port}/aibou-reload/"), timeout.Token);
        }

        using (var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(5) })
        using (HttpResponseMessage response = await httpClient.GetAsync(
                   $"http://localhost:{port}/aibou-reload/",
                   timeout.Token))
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using (var tcpClient = new TcpClient())
        {
            await tcpClient.ConnectAsync("localhost", port, timeout.Token);
            NetworkStream stream = tcpClient.GetStream();
            byte[] request = Encoding.ASCII.GetBytes(
                $"GET /aibou-reload/ HTTP/1.1\r\n" +
                $"Host: localhost:{port}\r\n" +
                "Upgrade: websocket\r\n" +
                "Connection: Upgrade\r\n" +
                "Sec-WebSocket-Version: 13\r\n" +
                "Sec-WebSocket-Key: invalid\r\n\r\n");
            await stream.WriteAsync(request, timeout.Token);
            byte[] response = new byte[1024];
            int count = await stream.ReadAsync(response, timeout.Token);
            Assert.Contains("500", Encoding.ASCII.GetString(response, 0, count));
        }

        while (activities.Count < 3)
        {
            await Task.Delay(10, timeout.Token);
        }

        Assert.Contains(activities, activity =>
            activity.Kind == ActivityKind.Server &&
            activity.Status == ActivityStatusCode.Unset &&
            activity.Outcome == "success" &&
            activity.HttpStatus == (int)HttpStatusCode.SwitchingProtocols);
        Assert.Contains(activities, activity =>
            activity.Kind == ActivityKind.Server &&
            activity.Status == ActivityStatusCode.Error &&
            activity.Outcome == "rejected" &&
            activity.HttpStatus == (int)HttpStatusCode.BadRequest);
        Assert.Contains(activities, activity =>
            activity.Kind == ActivityKind.Server &&
            activity.Status == ActivityStatusCode.Error &&
            activity.Outcome == "error" &&
            activity.HttpStatus == (int)HttpStatusCode.InternalServerError);
    }

    [Fact]
    [Trait(TestCategory.Name, TestCategory.Network)]
    public void ReloadPumpMiddleware_IncursZeroSteadyStateAllocations_WhenIdle()
    {
        var sink = new RecordingChangeSink();

        using IAibouHost host = AibouHostBuilder.Create()
            .AddContentSystem()
            .AddSingleton<IChangeSink>(sink)
            .AddDevelopmentHotReload(opts =>
            {
                opts.ContentRoot = string.Empty;
                opts.EnableMetadataUpdates = true;
            })
            .Build();

        host.Start();

        AllocationGate.AssertZeroTotalAllocations(() => host.Tick(1.0 / 60.0));

        // Trigger a code metadata update and verify the middleware notifies the sink on the next frame.
        MetadataUpdateChangeSource.UpdateApplication(null);
        host.Tick(1.0 / 60.0);

        Assert.Contains(sink.Changes, c => c.Kind == AssetKind.Code);
    }

    private static int GetFreeLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static byte[] CreateMinimalBmpRgba(int width, int height, byte r, byte g, byte b, byte a)
    {
        int pixelBytes = width * height * 4;
        int fileSize = 54 + pixelBytes;
        byte[] data = new byte[fileSize];

        data[0] = (byte)'B';
        data[1] = (byte)'M';
        BitConverter.TryWriteBytes(data.AsSpan(2, 4), fileSize);
        BitConverter.TryWriteBytes(data.AsSpan(10, 4), 54);
        BitConverter.TryWriteBytes(data.AsSpan(14, 4), 40);
        BitConverter.TryWriteBytes(data.AsSpan(18, 4), width);
        BitConverter.TryWriteBytes(data.AsSpan(22, 4), -height);
        BitConverter.TryWriteBytes(data.AsSpan(26, 2), (short)1);
        BitConverter.TryWriteBytes(data.AsSpan(28, 2), (short)32);
        BitConverter.TryWriteBytes(data.AsSpan(34, 4), pixelBytes);

        for (int i = 54; i < fileSize; i += 4)
        {
            data[i] = b;
            data[i + 1] = g;
            data[i + 2] = r;
            data[i + 3] = a;
        }

        return data;
    }

    private sealed class InMemoryContentProvider : IContentProvider
    {
        private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);

        public string Name => "InMemoryDevReload";
        public void Set(string uri, byte[] data) => _files[uri.Replace('\\', '/')] = data;
        public bool CanHandle(string uri) => _files.ContainsKey(uri.Replace('\\', '/'));

        public Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
        {
            if (!_files.TryGetValue(uri.Replace('\\', '/'), out byte[]? data))
            {
                throw new FileNotFoundException(uri);
            }

            return Task.FromResult<Stream>(new MemoryStream(data, writable: false));
        }
    }

    private sealed class RecordingChangeSink : IChangeSink
    {
        public List<AssetChange> Changes { get; } = new();

        public void OnAssetChanged(in AssetChange change) => Changes.Add(change);
    }
}
