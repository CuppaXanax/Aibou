using System.Numerics;
using Aibou.Platform;

namespace PocketDesk;

internal sealed class CartridgeDropTarget : IDropTarget, IDisposable
{
    internal const int MaxRomBytes = 8 * 1024 * 1024;
    private readonly GameBoyCartridgeImporter _importer;
    private readonly Action<Cartridge> _enqueue;
    private readonly Action<bool>? _hoverChanged;
    private readonly Action<string>? _status;
    private readonly object _gate = new();
    private CancellationTokenSource? _dropCancellation;
    private bool _hovering;
    private bool _disposed;

    internal bool IsHoveringValidRom => _hovering;

    internal CartridgeDropTarget(
        GameBoyCartridgeImporter importer,
        Action<Cartridge> enqueue,
        Action<bool>? hoverChanged = null,
        Action<string>? status = null)
    {
        _importer = importer ?? throw new ArgumentNullException(nameof(importer));
        _enqueue = enqueue ?? throw new ArgumentNullException(nameof(enqueue));
        _hoverChanged = hoverChanged;
        _status = status;
    }

    public DropEffect OnDragEnter(Vector2 position, IDataOffer offer) => UpdateHover(offer);

    public DropEffect OnDragOver(Vector2 position, IDataOffer offer) => UpdateHover(offer);

    private DropEffect UpdateHover(IDataOffer offer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        bool accepted = offer.Items.Any(IsSupportedRom);
        SetHover(accepted);
        return accepted ? DropEffect.Copy : DropEffect.None;
    }

    private static bool IsSupportedRom(IDataItem item) =>
        (Path.GetExtension(item.Name).Equals(".gb", StringComparison.OrdinalIgnoreCase) ||
         Path.GetExtension(item.Name).Equals(".gbc", StringComparison.OrdinalIgnoreCase)) &&
        (item.Length is null or <= MaxRomBytes);

    public void OnDragLeave() => SetHover(false);

    public void OnDrop(Vector2 position, IDataOffer offer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        SetHover(false);
        IDataItem? item = offer.Items.FirstOrDefault(IsSupportedRom);
        if (item is null)
        {
            Report("Drop ignored: expected a .gb or .gbc ROM no larger than 8 MiB.");
            return;
        }

        CancellationTokenSource cancellation;
        lock (_gate)
        {
            _dropCancellation?.Cancel();
            _dropCancellation?.Dispose();
            cancellation = new CancellationTokenSource();
            _dropCancellation = cancellation;
        }
        ValueTask<Stream> openTask;
        try
        {
            openTask = item.OpenReadAsync(cancellation.Token);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ObjectDisposedException
            or InvalidOperationException or NotSupportedException)
        {
            Report($"Cartridge drop rejected: {error.Message}");
            lock (_gate)
            {
                if (ReferenceEquals(_dropCancellation, cancellation))
                {
                    _dropCancellation = null;
                }
            }
            cancellation.Dispose();
            return;
        }
        _ = ProcessDropAsync(openTask, cancellation);
    }

    private async Task ProcessDropAsync(ValueTask<Stream> openTask, CancellationTokenSource cancellation)
    {
        try
        {
            using Stream source = await openTask.ConfigureAwait(false);
            using var data = new MemoryStream();
            byte[] buffer = new byte[32 * 1024];
            while (true)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                int read = await source.ReadAsync(buffer, cancellation.Token).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }
                if (data.Length + read > MaxRomBytes)
                {
                    throw new InvalidDataException("Cartridges larger than 8 MiB are not supported.");
                }
                data.Write(buffer, 0, read);
            }

            cancellation.Token.ThrowIfCancellationRequested();
            Cartridge cartridge = _importer.Import(data.ToArray());
            cancellation.Token.ThrowIfCancellationRequested();
            _enqueue(cartridge);
            Report($"Loaded {cartridge.Title}; swapping cartridge.");
        }
        catch (OperationCanceledException)
        {
            Report("Cartridge drop cancelled; current game unchanged.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException
            or ArgumentException or NotSupportedException or InvalidOperationException)
        {
            Report($"Cartridge drop rejected: {error.Message}");
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_dropCancellation, cancellation))
                {
                    _dropCancellation = null;
                }
            }
            cancellation.Dispose();
        }
    }

    private void SetHover(bool value)
    {
        if (_hovering == value)
        {
            return;
        }
        _hovering = value;
        _hoverChanged?.Invoke(value);
    }

    private void Report(string message)
    {
        if (_status is not null)
        {
            _status(message);
        }
        else
        {
            Console.Error.WriteLine(message);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        SetHover(false);
        lock (_gate)
        {
            _dropCancellation?.Cancel();
            _dropCancellation?.Dispose();
            _dropCancellation = null;
        }
    }
}
