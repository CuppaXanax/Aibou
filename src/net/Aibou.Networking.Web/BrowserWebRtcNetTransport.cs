using System.Collections.Concurrent;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text.Json;
using Aibou.Networking;

namespace Aibou.Networking.Web;

/// <summary>
/// Browser WebRTC DataChannel implementation of <see cref="INetTransport"/>. ICE negotiation is exposed for use with an <see cref="ISignalingClient"/>.
/// </summary>
[SupportedOSPlatform("browser")]
public sealed partial class BrowserWebRtcNetTransport : INetTransport
{
    private static readonly ConcurrentDictionary<int, BrowserWebRtcNetTransport> Active = new();
    private static int _nextHandle;
    private readonly Queue<NetTransportEvent> _events = new();
    private readonly bool[] _openChannels = new bool[Enum.GetValues<NetChannelKind>().Length];
    private readonly int _handle;
    private bool _disposed;
    private bool _connected;
    private bool _peerConnected;
    private bool _terminal;
    private bool _cleanupPending;
    private readonly PacketBufferPool _pool;
    private readonly bool _ownsPool;

    private BrowserWebRtcNetTransport(int handle, PacketBufferPool? pool)
    {
        _handle = handle;
        _pool = pool ?? new PacketBufferPool();
        _ownsPool = pool is null;
    }

    /// <inheritdoc />
    public bool IsServer => false;

    /// <inheritdoc />
    public PacketBufferPool BufferPool => _pool;

    /// <summary>
    /// Creates a browser peer connection and its three delivery-class DataChannels.
    /// </summary>
    /// <param name="iceServers">STUN/TURN servers, including externally obtained short-lived TURN credentials.</param>
    /// <param name="relayOnly">Restricts ICE to TURN relay candidates. Use this for relay acceptance checks.</param>
    /// <param name="bufferPool">Optional packet buffer pool.</param>
    /// <param name="moduleUrl">URL of the packaged WebRTC JavaScript module.</param>
    public static async Task<BrowserWebRtcNetTransport> CreateAsync(
        IReadOnlyList<IceServerConfig> iceServers,
        bool relayOnly = false,
        PacketBufferPool? bufferPool = null,
        string moduleUrl = "../_content/Aibou.Networking.Web/aibou-webrtc.js")
    {
        ArgumentNullException.ThrowIfNull(iceServers);
        if (!OperatingSystem.IsBrowser())
        {
            throw new PlatformNotSupportedException("BrowserWebRtcNetTransport is only available in browser-wasm.");
        }

        await JSHost.ImportAsync("aibouWebRtc", moduleUrl);
        int handle = Interlocked.Increment(ref _nextHandle);
        var transport = new BrowserWebRtcNetTransport(handle, bufferPool);
        if (!Active.TryAdd(handle, transport))
        {
            transport.Dispose();
            throw new InvalidOperationException("Could not register the browser WebRTC peer.");
        }

        try
        {
            string json = JsonSerializer.Serialize(iceServers.Select(server => new BrowserIceServerPayload(
                server.Url,
                server.Username,
                server.Credential)).ToArray(), BrowserWebRtcJsonContext.Default.BrowserIceServerPayloadArray);
            JsCreatePeer(handle, json, relayOnly);
            return transport;
        }
        catch
        {
            transport.Dispose();
            throw;
        }
    }

    /// <summary>Creates a local SDP offer. Forward it through the signaling service.</summary>
    public void CreateOffer() => JsCreateOffer(_handle);

    /// <summary>Applies an SDP description received from the signaling service.</summary>
    public void SetRemoteDescription(string type, string sdp)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentException.ThrowIfNullOrWhiteSpace(sdp);
        JsSetRemoteDescription(_handle, type, sdp);
    }

    /// <summary>Adds a trickled ICE candidate received from the signaling service.</summary>
    public void AddIceCandidate(string candidate, string? sdpMid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(candidate);
        JsAddIceCandidate(_handle, candidate, sdpMid);
    }

    /// <summary>Gets the next local SDP or ICE candidate produced by the browser.</summary>
    public bool TryDequeueLocalSignal(out SignalingMessageKind kind, out string payload, out string metadata)
    {
        if (_localSignals.TryDequeue(out var signal))
        {
            kind = signal.Kind;
            payload = signal.Payload;
            metadata = signal.Metadata;
            return true;
        }

        kind = default;
        payload = string.Empty;
        metadata = string.Empty;
        return false;
    }

    private readonly Queue<(SignalingMessageKind Kind, string Payload, string Metadata)> _localSignals = new();

    /// <inheritdoc />
    public bool TryPollEvent(out NetTransportEvent transportEvent)
    {
        if (_cleanupPending)
        {
            _cleanupPending = false;
            if (Active.TryRemove(_handle, out _))
            {
                JsClose(_handle);
            }
        }

        if (_events.TryDequeue(out transportEvent))
        {
            return true;
        }

        transportEvent = default;
        return false;
    }

    /// <inheritdoc />
    public bool TrySend(NetConnectionId connectionId, NetChannelKind channel, ReadOnlySpan<byte> payload)
    {
        if (_disposed || _terminal || connectionId.Value != 1 || (byte)channel > (byte)NetChannelKind.Control ||
            payload.Length > PacketBufferPool.SafePayloadBudget || !_openChannels[(int)channel])
        {
            return false;
        }

        return JsSend(_handle, (int)channel, payload.ToArray());
    }

    /// <inheritdoc />
    public void Disconnect(NetConnectionId connectionId)
    {
        if (connectionId.Value == 1 && !_disposed && !_terminal)
        {
            MarkDisconnected();
            Active.TryRemove(_handle, out _);
            JsClose(_handle);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _terminal = true;
        Active.TryRemove(_handle, out _);
        JsClose(_handle);
        while (_events.TryDequeue(out NetTransportEvent transportEvent))
        {
            if (transportEvent.Kind == NetTransportEventKind.Data)
            {
                transportEvent.Packet.Release();
            }
        }

        if (_ownsPool)
        {
            _pool.Dispose();
        }
    }

    private void OnState(int state)
    {
        if (state == 1)
        {
            _peerConnected = true;
            TryEmitConnected();
        }
        else if (state == 3)
        {
            _peerConnected = false;
        }
        else if (state == 2 && !_terminal)
        {
            MarkDisconnected();
            _cleanupPending = true;
        }
    }

    private void MarkDisconnected()
    {
        _terminal = true;
        if (_connected)
        {
            _connected = false;
            _events.Enqueue(new NetTransportEvent(NetTransportEventKind.Disconnected, new NetConnectionId(1)));
        }
    }

    private void OnChannelOpen(int channel)
    {
        if ((uint)channel < (uint)_openChannels.Length)
        {
            _openChannels[channel] = true;
            TryEmitConnected();
        }
    }

    private void TryEmitConnected()
    {
        if (!_terminal && _peerConnected && !_connected && _openChannels.All(isOpen => isOpen))
        {
            _connected = true;
            _events.Enqueue(new NetTransportEvent(NetTransportEventKind.Connected, new NetConnectionId(1)));
        }
    }

    private void OnData(int channel, byte[] bytes)
    {
        if (_disposed || _terminal || (uint)channel >= (uint)_openChannels.Length || bytes.Length > _pool.BufferSize ||
            !_pool.TryRent(out PacketBuffer buffer))
        {
            return;
        }

        bytes.AsSpan().CopyTo(buffer.BufferSpan);
        _events.Enqueue(new NetTransportEvent(
            NetTransportEventKind.Data,
            new NetConnectionId(1),
            (NetChannelKind)channel,
            buffer.WithLength(bytes.Length)));
    }

    private void OnLocalSignal(int kind, string payload, string metadata)
    {
        if (kind == 0)
        {
            _localSignals.Enqueue((SignalingMessageKind.Offer, payload, metadata));
        }
        else if (kind == 1)
        {
            _localSignals.Enqueue((SignalingMessageKind.Answer, payload, metadata));
        }
        else if (kind == 2)
        {
            _localSignals.Enqueue((SignalingMessageKind.IceCandidate, payload, metadata));
        }
    }

    [JSExport]
    internal static void OnPeerState(int handle, int state)
    {
        if (Active.TryGetValue(handle, out BrowserWebRtcNetTransport? peer))
        {
            peer.OnState(state);
        }
    }

    [JSExport]
    internal static void OnChannelOpen(int handle, int channel)
    {
        if (Active.TryGetValue(handle, out BrowserWebRtcNetTransport? peer))
        {
            peer.OnChannelOpen(channel);
        }
    }

    [JSExport]
    internal static void OnData(int handle, int channel, [JSMarshalAs<JSType.Array<JSType.Number>>] byte[] bytes)
    {
        if (Active.TryGetValue(handle, out BrowserWebRtcNetTransport? peer))
        {
            peer.OnData(channel, bytes);
        }
    }

    [JSExport]
    internal static void OnLocalSignal(int handle, int kind, string payload, string metadata)
    {
        if (Active.TryGetValue(handle, out BrowserWebRtcNetTransport? peer))
        {
            peer.OnLocalSignal(kind, payload, metadata);
        }
    }

    [JSImport("createPeer", "aibouWebRtc")]
    private static partial void JsCreatePeer(int handle, string iceServersJson, bool relayOnly);

    [JSImport("createOffer", "aibouWebRtc")]
    private static partial void JsCreateOffer(int handle);

    [JSImport("setRemoteDescription", "aibouWebRtc")]
    private static partial void JsSetRemoteDescription(int handle, string type, string sdp);

    [JSImport("addIceCandidate", "aibouWebRtc")]
    private static partial void JsAddIceCandidate(int handle, string candidate, string? sdpMid);

    [JSImport("send", "aibouWebRtc")]
    private static partial bool JsSend(int handle, int channel, [JSMarshalAs<JSType.Array<JSType.Number>>] byte[] bytes);

    [JSImport("close", "aibouWebRtc")]
    private static partial void JsClose(int handle);
}
