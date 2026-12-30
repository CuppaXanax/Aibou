using System.Collections.Concurrent;
using Aibou.Content;
using Aibou.Drawing;
using Aibou.Drawing.Fonts;
using Xunit;

namespace Aibou.UnitTests;

public sealed class DrawingFontsTests
{
    [Fact]
    public async Task ContentFallbackLoadsOnlyRequestedUnicodeSubsetsAndDeduplicatesConcurrentReads()
    {
        byte[] fontData = DrawingTypographyTests.CreateMinimalFont();
        TestContentProvider provider = new(fontData);
        using ContentFontFallbackLoader loader = new(provider,
        [
            new DrawingFontUnicodeSubset('A', 'Z', "fonts/latin.ttf"),
            new DrawingFontUnicodeSubset(0x1f600, 0x1f64f, "fonts/emoji.ttf")
        ]);
        provider.HoldReads = true;
        provider.ExpectedOpenCount = 2;
        EmptyFontFace primary = new();

        Task<DrawingFontFallbackChain> first = loader.LoadFallbackChainAsync([primary], "A😀".AsMemory());
        await provider.AllReadsStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Task<DrawingFontFallbackChain> second = loader.LoadFallbackChainAsync([primary], "😀".AsMemory());
        Assert.Equal(2, provider.OpenCount);
        provider.ReleaseReads.TrySetResult();
        DrawingFontFallbackChain[] chains = await Task.WhenAll(first, second);

        Assert.True(provider.OpenCount == 2, string.Join(",", provider.OpenedUris));
        Assert.True(chains[0].FaceCount == 3,
            $"Faces: {chains[0].FaceCount}/{chains[1].FaceCount}; opened: {string.Join(",", provider.OpenedUris)}");
        Assert.True(chains[0].TryGetGlyphId('A', out uint latinGlyph));
        Assert.Equal(2u, latinGlyph >> 24);
        Assert.True(chains[0].TryGetGlyphId(0x1f600, out uint emojiGlyph));
        Assert.Equal(2u, emojiGlyph >> 24);
        Assert.True(chains[1].TryGetGlyphId(0x1f600, out _));
    }

    [Fact]
    public async Task ContentFallbackHonorsCancellationAndRetriesFailedOrMalformedReads()
    {
        TestContentProvider provider = new(DrawingTypographyTests.CreateMinimalFont());
        using ContentFontFallbackLoader loader = new(provider,
            [new DrawingFontUnicodeSubset('A', 'Z', "fonts/retry.ttf")]);
        provider.BlockReads = true;
        using CancellationTokenSource cancellation = new();

        Task<DrawingFontFallbackChain> canceledLoad =
            loader.LoadFallbackChainAsync([new VectorBuiltinFontFace()], "A".AsMemory(), cancellation.Token);
        await provider.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceledLoad);
        await provider.ReadCanceled.Task.WaitAsync(TimeSpan.FromSeconds(5));

        provider.BlockReads = false;
        provider.Bytes = [1, 2, 3];
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            loader.LoadFallbackChainAsync([new VectorBuiltinFontFace()], "A".AsMemory()));
        provider.Bytes = DrawingTypographyTests.CreateMinimalFont();
        DrawingFontFallbackChain retry = await loader.LoadFallbackChainAsync(
            [new VectorBuiltinFontFace()], "A".AsMemory());

        Assert.Equal(3, provider.OpenCount);
        Assert.True(retry.TryGetGlyphId('A', out _));
    }

    [Fact]
    public async Task CanceledLastWaiterCanRetryWhileTheOldProviderReadIsStillDraining()
    {
        DrainingContentProvider provider = new(DrawingTypographyTests.CreateMinimalFont());
        using ContentFontFallbackLoader loader = new(provider,
            [new DrawingFontUnicodeSubset('A', 'Z', "font.ttf")]);
        using CancellationTokenSource cancellation = new();

        Task<DrawingFontFallbackChain> oldRequest =
            loader.LoadFallbackChainAsync([new VectorBuiltinFontFace()], "A".AsMemory(), cancellation.Token);
        await provider.FirstReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => oldRequest);
        await provider.FirstReadCanceled.Task.WaitAsync(TimeSpan.FromSeconds(5));

        try
        {
            Assert.False(provider.FirstReadReturned.Task.IsCompleted);
            DrawingFontFallbackChain retry = await loader.LoadFallbackChainAsync(
                [new VectorBuiltinFontFace()], "A".AsMemory()).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(retry.TryGetGlyphId('A', out _));
            Assert.Equal(2, provider.OpenCount);
            Assert.False(provider.FirstReadReturned.Task.IsCompleted);
        }
        finally
        {
            provider.ReleaseFirstRead.TrySetResult();
            await provider.FirstReadStreamDisposed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task CancelingOneOfTwoSubsetWaitersDoesNotCancelTheSharedRead()
    {
        DrainingContentProvider provider = new(DrawingTypographyTests.CreateMinimalFont());
        using ContentFontFallbackLoader loader = new(provider,
            [new DrawingFontUnicodeSubset('A', 'Z', "font.ttf")]);
        using CancellationTokenSource firstCancellation = new();

        Task<DrawingFontFallbackChain> first = loader.LoadFallbackChainAsync(
            [new VectorBuiltinFontFace()], "A".AsMemory(), firstCancellation.Token);
        await provider.FirstReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Task<DrawingFontFallbackChain> second = loader.LoadFallbackChainAsync(
            [new VectorBuiltinFontFace()], "A".AsMemory());
        firstCancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);

        Assert.False(provider.FirstReadCanceled.Task.IsCompleted);
        provider.ReleaseFirstRead.TrySetResult();
        DrawingFontFallbackChain result = await second.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(result.TryGetGlyphId('A', out _));
        Assert.Equal(1, provider.OpenCount);
        Assert.False(provider.FirstReadCanceled.Task.IsCompleted);
    }

    [Fact]
    public async Task ContentFallbackDisposalReleasesLoadedFacesAndRejectsAbsolutePaths()
    {
        string absoluteFontPath = Path.Combine(Path.GetPathRoot(AppContext.BaseDirectory)!, "fonts", "font.ttf");
        Assert.Throws<ArgumentException>(() => new DrawingFontUnicodeSubset('A', 'Z', absoluteFontPath));
        Assert.Throws<ArgumentException>(() => new DrawingFontUnicodeSubset('A', 'Z', "../font.ttf"));

        TestContentProvider provider = new(DrawingTypographyTests.CreateMinimalFont());
        ContentFontFallbackLoader loader = new(provider, [new DrawingFontUnicodeSubset('A', 'Z', "font.ttf")]);
        DrawingFontFallbackChain chain = await loader.LoadFallbackChainAsync(
            [new VectorBuiltinFontFace()], "A".AsMemory());

        loader.Dispose();
        Assert.Throws<ObjectDisposedException>(() => chain.TryGetGlyphId(0x1f600, out _));
        loader.Dispose();
    }

    [Fact]
    public async Task LoadedSubsetFallbackChainHasZeroSteadyStateAllocation()
    {
        TestContentProvider provider = new(DrawingTypographyTests.CreateMinimalFont());
        using ContentFontFallbackLoader loader = new(provider, [new DrawingFontUnicodeSubset('A', 'Z', "font.ttf")]);
        DrawingFontFallbackChain chain = await loader.LoadFallbackChainAsync(
            [new VectorBuiltinFontFace()], "A".AsMemory());

        AllocationGate.AssertZeroAllocation(() => chain.TryGetGlyphId('A', out _));
    }

    [Fact]
    public void DiscoversAndOpensAnInstalledSystemFontWhenSupported()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
        {
            return;
        }

        DrawingSystemFont? systemFont = DrawingSystemFontCatalog.Discover().FirstOrDefault();
        if (systemFont is null)
        {
            return;
        }

        using TrueTypeFontFace face = systemFont.OpenFace();
        Assert.Equal(systemFont.FamilyName, face.FamilyName);
        Assert.True(face.UnitsPerEm > 0);
    }

    [Fact]
    public void FontDiscoveryFallsBackToSystemDirectoriesWhenFontconfigFails()
    {
        string root = Path.GetPathRoot(AppContext.BaseDirectory)!;
        List<string> directories = OperatingSystem.IsWindows()
            ? [Environment.GetFolderPath(Environment.SpecialFolder.Fonts)]
            : OperatingSystem.IsLinux()
                ? [
                    Path.Combine(root, "usr", "share", "fonts"),
                    Path.Combine(root, "usr", "local", "share", "fonts"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "fonts"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".fonts")
                ]
                : [];

        List<string> fontFiles = DrawingSystemFontCatalog.DiscoverWithFallback(
            static () => throw new TimeoutException("Simulated fontconfig timeout."),
            directories);
        if (fontFiles.Count == 0)
        {
            return;
        }

        Assert.All(fontFiles, static file => Assert.True(File.Exists(file)));
        Assert.All(fontFiles, static file => Assert.EndsWith(".ttf", file, StringComparison.OrdinalIgnoreCase));
        bool parsedAnyTrueTypeFace = false;
        foreach (string fontFile in fontFiles)
        {
            try
            {
                using TrueTypeFontFace face = new(File.ReadAllBytes(fontFile));
                if (face.UnitsPerEm > 0)
                {
                    parsedAnyTrueTypeFace = true;
                    break;
                }
            }
            catch (ArgumentException)
            {
                // Skip bitmap/color emoji or CFF-only .ttf files (e.g. NotoColorEmoji.ttf) without a loca table.
            }
        }
        Assert.True(parsedAnyTrueTypeFace, "Expected at least one discovered .ttf font to parse as a TrueTypeFontFace.");
    }

    private sealed class TestContentProvider(byte[] bytes) : IContentProvider
    {
        private int _openCount;
        public ConcurrentQueue<string> OpenedUris { get; } = new();
        public string Name => "Test";
        public int OpenCount => Volatile.Read(ref _openCount);
        public byte[] Bytes { get; set; } = bytes;
        public bool BlockReads { get; set; }
        public bool HoldReads { get; set; }
        public int ExpectedOpenCount { get; set; } = 1;
        public TaskCompletionSource ReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReadCanceled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource AllReadsStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseReads { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool CanHandle(string uri) => uri.StartsWith("fonts/", StringComparison.Ordinal) || uri == "font.ttf";

        public async Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _openCount);
            OpenedUris.Enqueue(uri);
            if (HoldReads)
            {
                if (OpenCount >= ExpectedOpenCount)
                {
                    AllReadsStarted.TrySetResult();
                }
                await ReleaseReads.Task.WaitAsync(cancellationToken);
            }
            if (BlockReads)
            {
                ReadStarted.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    ReadCanceled.TrySetResult();
                    throw;
                }
            }

            return new MemoryStream(Bytes, writable: false);
        }
    }

    private sealed class EmptyFontFace : IDrawingFontFace
    {
        public string FamilyName => "Empty";
        public float UnitsPerEm => 1000;
        public float Ascent => 800;
        public float Descent => -200;
        public float LineGap => 0;
        public bool TryGetGlyphId(int codePoint, out uint glyphId)
        {
            glyphId = 0;
            return false;
        }
        public DrawingGlyphMetrics GetGlyphMetrics(uint glyphId, float fontSize) => default;
        public bool TryGetGlyphOutline(uint glyphId, float fontSize, DrawingPathBuilder builder) => false;
    }

    private sealed class DrainingContentProvider(byte[] bytes) : IContentProvider
    {
        private int _openCount;
        public string Name => "DrainingTest";
        public int OpenCount => Volatile.Read(ref _openCount);
        public TaskCompletionSource FirstReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource FirstReadCanceled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseFirstRead { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource FirstReadReturned { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource FirstReadStreamDisposed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool CanHandle(string uri) => uri == "font.ttf";

        public async Task<Stream> OpenReadAsync(string uri, CancellationToken cancellationToken = default)
        {
            int open = Interlocked.Increment(ref _openCount);
            if (open != 1)
            {
                return new MemoryStream(bytes, writable: false);
            }

            using CancellationTokenRegistration registration =
                cancellationToken.Register(() => FirstReadCanceled.TrySetResult());
            FirstReadStarted.TrySetResult();
            await ReleaseFirstRead.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
            FirstReadReturned.TrySetResult();
            return new TrackingMemoryStream(bytes, FirstReadStreamDisposed);
        }
    }

    private sealed class TrackingMemoryStream(byte[] bytes, TaskCompletionSource disposed) : MemoryStream(bytes, writable: false)
    {
        public override ValueTask DisposeAsync()
        {
            disposed.TrySetResult();
            return base.DisposeAsync();
        }
    }
}
