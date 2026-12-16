using System.Buffers;

namespace Aibou.Content;

internal static class AssetReader
{
    internal static async Task<Stream> OpenAsync(IContentProvider provider, string uri, long limit, CancellationToken token)
    {
        Stream source = await provider.OpenReadAsync(uri, token).ConfigureAwait(false);
        try
        {
            if (source.CanSeek)
            {
                if (source.Length - source.Position > limit)
                {
                    throw TooLarge(uri, limit);
                }

                return source;
            }
        }
        catch
        {
            await source.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        var buffered = new MemoryStream();
        try
        {
            await using (source.ConfigureAwait(false))
            {
                byte[] chunk = ArrayPool<byte>.Shared.Rent(64 * 1024);
                try
                {
                    while (true)
                    {
                        long remaining = limit - buffered.Length;
                        int count = remaining < chunk.Length ? (int)remaining + 1 : chunk.Length;
                        int read = await source.ReadAsync(chunk.AsMemory(0, count), token).ConfigureAwait(false);
                        if (read == 0)
                        {
                            break;
                        }

                        if (read > remaining)
                        {
                            throw TooLarge(uri, limit);
                        }

                        await buffered.WriteAsync(chunk.AsMemory(0, read), token).ConfigureAwait(false);
                    }
                }
                finally { ArrayPool<byte>.Shared.Return(chunk); }
            }
            buffered.Position = 0;
            return buffered;
        }
        catch
        {
            await buffered.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static InvalidDataException TooLarge(string uri, long limit) =>
        new($"Asset '{uri}' exceeds the configured {limit} byte limit.");
}
