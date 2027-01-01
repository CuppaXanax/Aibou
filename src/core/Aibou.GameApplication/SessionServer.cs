using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;

namespace Aibou.GameApplication;

/// <summary>
/// Accepts session requests on a named pipe that only the current user on this machine can open, and queues them for the
/// host thread. Each connection carries one request line and one response line.
/// </summary>
[UnsupportedOSPlatform("browser")]
internal sealed class SessionServer : IDisposable
{
    private static readonly byte[] NewLine = "\n"u8.ToArray();

    private readonly string _name;
    private readonly BlockingCollection<SessionCall> _calls = [];
    private readonly CancellationTokenSource _closing = new();
    private readonly CancellationTokenSource _stopRequested = new();
    private readonly Task _accepting;

    public SessionServer(string name)
    {
        _name = name;
        // On Windows this fails if another process owns the name. Unix leaves socket files behind after a crash,
        // so there the client checks for a live session instead.
        NamedPipeServerStream first = CreatePipe(OperatingSystem.IsWindows() ? PipeOptions.FirstPipeInstance : PipeOptions.None);
        _accepting = AcceptAsync(first);
    }

    public SessionCall Take(CancellationToken cancellationToken) => _calls.Take(cancellationToken);

    private NamedPipeServerStream CreatePipe(PipeOptions extra = PipeOptions.None) => new(
        _name,
        PipeDirection.InOut,
        NamedPipeServerStream.MaxAllowedServerInstances,
        PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | extra);

    private async Task AcceptAsync(NamedPipeServerStream pipe)
    {
        var serving = new List<Task>();
        while (true)
        {
            NamedPipeServerStream current = pipe;
            bool connected = true;
            try
            {
                await current.WaitForConnectionAsync(_closing.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await current.DisposeAsync().ConfigureAwait(false);
                await Task.WhenAll(serving).ConfigureAwait(false);
                return;
            }
            catch (IOException)
            {
                // The client left between connecting and being accepted.
                connected = false;
            }

            // Create the next instance before releasing this one, so the name is never up for grabs.
            pipe = CreatePipe();
            if (connected)
            {
                serving.RemoveAll(static task => task.IsCompletedSuccessfully);
                serving.Add(ServeAsync(current));
            }
            else
            {
                await current.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        SessionCall? call = null;
        using var gone = CancellationTokenSource.CreateLinkedTokenSource(_stopRequested.Token);
        try
        {
            await using (pipe.ConfigureAwait(false))
            {
                using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
                if (await reader.ReadLineAsync(_closing.Token).ConfigureAwait(false) is not { } request)
                {
                    return;
                }

                if (IsStop(request))
                {
                    // Interrupts an advance that is still running, so stop never waits behind it.
                    await _stopRequested.CancelAsync().ConfigureAwait(false);
                }
                call = new SessionCall(request, gone.Token);
                _calls.Add(call);

                // Clients send nothing further, so this read ends only when the client disconnects.
                Task disconnected = reader.ReadLineAsync(_closing.Token).AsTask();
                if (await Task.WhenAny(call.Response, disconnected).ConfigureAwait(false) == disconnected)
                {
                    await gone.CancelAsync().ConfigureAwait(false);
                }
                byte[] response = await call.Response.WaitAsync(_closing.Token).ConfigureAwait(false);
                await pipe.WriteAsync(response, _closing.Token).ConfigureAwait(false);
                await pipe.WriteAsync(NewLine, _closing.Token).ConfigureAwait(false);
                await pipe.FlushAsync(_closing.Token).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is IOException or OperationCanceledException or InvalidOperationException)
        {
            // The client disconnected or the session is closing; there is nobody left to answer.
        }
        finally
        {
            call?.MarkDelivered();
        }
    }

    private static bool IsStop(string request)
    {
        try
        {
            return JsonSerializer.Deserialize(request, SessionJsonContext.Default.SessionRequest)?.Command == "stop";
        }
        catch (JsonException)
        {
            // The runner reports malformed requests to the client.
            return false;
        }
    }

    public void Dispose()
    {
        _closing.Cancel();
        _accepting.GetAwaiter().GetResult();
        _calls.Dispose();
        _stopRequested.Dispose();
        _closing.Dispose();
    }
}
