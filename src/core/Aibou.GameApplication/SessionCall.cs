namespace Aibou.GameApplication;

/// <summary>One client request waiting for the host thread, and the response on its way back.</summary>
internal sealed class SessionCall(string request, CancellationToken cancellationToken)
{
    private readonly TaskCompletionSource<byte[]> _response = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _delivered = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string Request { get; } = request;
    public CancellationToken CancellationToken { get; } = cancellationToken;
    public Task<byte[]> Response => _response.Task;

    /// <summary>Gets a task that completes once the response was sent or its client is gone.</summary>
    public Task Delivered => _delivered.Task;

    public void Respond(byte[] response) => _response.TrySetResult(response);
    public void MarkDelivered() => _delivered.TrySetResult();
}
