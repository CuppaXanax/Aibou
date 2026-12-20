using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Aibou.Networking;

namespace Aibou.Plugin.LibDataChannel;

/// <summary>
/// Native libdatachannel WebRTC transport. Each signaling peer gets a separate connection; create one transport instance per host/client session.
/// </summary>
#pragma warning disable AIBOU034 // PeerState is private to this transport and its readonly monitor is a stable per-peer gate.
public sealed class LibDataChannelNetTransport : INetTransport
{
    private const int NativeSuccess = 0;
    private const int NativeStateConnected = 2;
    private static readonly Native.DescriptionCallback DescriptionCallback = OnLocalDescription;
    private static readonly Native.CandidateCallback CandidateCallback = OnLocalCandidate;
    private static readonly Native.StateCallback StateCallback = OnState;
    private static readonly Native.DataChannelCallback DataChannelCallback = OnRemoteDataChannel;
    private static readonly Native.MessageCallback MessageCallback = OnData;
    private static readonly Native.OpenCallback OpenCallback = OnOpen;
    private static readonly Native.OpenCallback ClosedCallback = OnClosed;
    private readonly ConcurrentDictionary<uint, PeerState> _peers = new();
    private readonly ConcurrentQueue<PeerState> _pendingCleanup = new();
    private readonly ConcurrentQueue<NetTransportEvent> _events = new();
    private readonly ConcurrentQueue<(NetConnectionId Connection, SignalingMessageKind Kind, string Payload, string Metadata)> _signals = new();
    private readonly PacketBufferPool _pool;
    private readonly bool _ownsPool;
    private int _nextConnectionId;
    private int _disposed;

    private sealed class PeerState
    {
        public required LibDataChannelNetTransport Owner;
        public required NetConnectionId ConnectionId;
        public required int PeerConnection;
        public GCHandle Root;
        public readonly int[] Channels = new int[Enum.GetValues<NetChannelKind>().Length];
        public readonly bool[] Open = new bool[Enum.GetValues<NetChannelKind>().Length];
        public readonly object Sync = new();
        public int PeerConnected;
        public int Connected;
        public int Terminal;
        public int CleanupStarted;
    }

    /// <summary>Creates a native DataChannel transport.</summary>
    /// <param name="isServer">Whether this endpoint accepts the remote peer's offer.</param>
    /// <param name="bufferPool">Optional fixed-capacity packet pool.</param>
    public LibDataChannelNetTransport(bool isServer, PacketBufferPool? bufferPool = null)
    {
        IsServer = isServer;
        _pool = bufferPool ?? new PacketBufferPool();
        _ownsPool = bufferPool is null;
    }

    /// <inheritdoc />
    public bool IsServer { get; }

    /// <inheritdoc />
    public PacketBufferPool BufferPool => _pool;

    /// <summary>Creates a peer connection and returns its logical connection identifier for SDP and ICE operations.</summary>
    public NetConnectionId CreatePeerConnection(
        IReadOnlyList<IceServerConfig> iceServers,
        bool relayOnly = false,
        bool initiateOffer = false)
    {
        ArgumentNullException.ThrowIfNull(iceServers);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        string[] urls = iceServers.Select(FormatIceServer).ToArray();
        IntPtr[] urlPointers = new IntPtr[urls.Length];
        IntPtr pointerArray = IntPtr.Zero;
        try
        {
            for (int i = 0; i < urls.Length; i++)
            {
                urlPointers[i] = Marshal.StringToCoTaskMemUTF8(urls[i]);
            }

            if (urls.Length > 0)
            {
                pointerArray = Marshal.AllocHGlobal(checked(IntPtr.Size * urls.Length));
                Marshal.Copy(urlPointers, 0, pointerArray, urls.Length);
            }

            var configuration = new Native.Configuration
            {
                IceServers = pointerArray,
                IceServersCount = urls.Length,
                IceTransportPolicy = relayOnly ? 1 : 0,
                DisableAutoNegotiation = 1
            };
            int pc = Native.CreatePeerConnection(ref configuration);
            CheckNative(pc, "create peer connection");
            uint idValue = unchecked((uint)Interlocked.Increment(ref _nextConnectionId));
            if (idValue == 0)
            {
                idValue = unchecked((uint)Interlocked.Increment(ref _nextConnectionId));
            }

            var state = new PeerState
            {
                Owner = this,
                ConnectionId = new NetConnectionId(idValue),
                PeerConnection = pc,
                Root = default
            };
            state.Root = GCHandle.Alloc(state);
            try
            {
                Native.SetUserPointer(pc, GCHandle.ToIntPtr(state.Root));
                CheckNative(Native.SetLocalDescriptionCallback(pc, DescriptionCallback), "register local-description callback");
                CheckNative(Native.SetLocalCandidateCallback(pc, CandidateCallback), "register local-candidate callback");
                CheckNative(Native.SetStateChangeCallback(pc, StateCallback), "register connection-state callback");
                CheckNative(Native.SetDataChannelCallback(pc, DataChannelCallback), "register remote DataChannel callback");
                if (!_peers.TryAdd(idValue, state))
                {
                    throw new InvalidOperationException("The generated WebRTC connection ID was already in use.");
                }

                if (initiateOffer)
                {
                    CreateDataChannel(state, NetChannelKind.Unreliable);
                    CreateDataChannel(state, NetChannelKind.ReliableOrdered);
                    CreateDataChannel(state, NetChannelKind.Control);
                    CheckNative(Native.SetLocalDescription(pc, "offer"), "create SDP offer");
                }

                return state.ConnectionId;
            }
            catch
            {
                _peers.TryRemove(idValue, out _);
                CleanupPeer(state);

                throw;
            }
        }
        finally
        {
            if (pointerArray != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(pointerArray);
            }

            foreach (IntPtr pointer in urlPointers)
            {
                if (pointer != IntPtr.Zero)
                {
                    Marshal.FreeCoTaskMem(pointer);
                }
            }
        }
    }

    /// <summary>Applies an SDP description received through signaling.</summary>
    public void SetRemoteDescription(NetConnectionId connectionId, string type, string sdp)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentException.ThrowIfNullOrWhiteSpace(sdp);
        PeerState peer = GetPeer(connectionId);
        CheckNative(Native.SetRemoteDescription(peer.PeerConnection, sdp, type), "apply remote SDP");
        if (string.Equals(type, "offer", StringComparison.Ordinal))
        {
            CheckNative(Native.SetLocalDescription(peer.PeerConnection, "answer"), "create SDP answer");
        }
    }

    /// <summary>Adds a trickled ICE candidate received through signaling.</summary>
    public void AddIceCandidate(NetConnectionId connectionId, string candidate, string? sdpMid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(candidate);
        PeerState peer = GetPeer(connectionId);
        CheckNative(Native.AddRemoteCandidate(peer.PeerConnection, candidate, sdpMid), "add remote ICE candidate");
    }

    /// <summary>Starts or restarts SDP negotiation and emits the resulting local description through <see cref="TryDequeueLocalSignal"/>.</summary>
    public void CreateOffer(NetConnectionId connectionId) =>
        CheckNative(Native.SetLocalDescription(GetPeer(connectionId).PeerConnection, "offer"), "create SDP offer");

    /// <summary>Gets the next local SDP or ICE candidate for signaling.</summary>
    public bool TryDequeueLocalSignal(out NetConnectionId connectionId, out SignalingMessageKind kind, out string payload, out string metadata)
    {
        if (_signals.TryDequeue(out var signal))
        {
            connectionId = signal.Connection;
            kind = signal.Kind;
            payload = signal.Payload;
            metadata = signal.Metadata;
            return true;
        }

        connectionId = NetConnectionId.Invalid;
        kind = default;
        payload = string.Empty;
        metadata = string.Empty;
        return false;
    }

    /// <inheritdoc />
    public bool TryPollEvent(out NetTransportEvent transportEvent)
    {
        DrainPendingCleanup();
        return _events.TryDequeue(out transportEvent);
    }

    /// <inheritdoc />
    public bool TrySend(NetConnectionId connectionId, NetChannelKind channel, ReadOnlySpan<byte> payload)
    {
        if (Volatile.Read(ref _disposed) != 0 || payload.Length > PacketBufferPool.SafePayloadBudget ||
            !_peers.TryGetValue(connectionId.Value, out PeerState? peer) ||
            (uint)channel >= (uint)peer.Channels.Length ||
            Volatile.Read(ref peer.Terminal) != 0)
        {
            return false;
        }

        lock (peer.Sync)
        {
            if (!peer.Open[(int)channel] || peer.Terminal != 0)
            {
                return false;
            }

            unsafe
            {
                fixed (byte* bytes = payload)
                {
                    return Native.SendMessage(peer.Channels[(int)channel], (IntPtr)bytes, payload.Length) == NativeSuccess;
                }
            }
        }
    }

    /// <inheritdoc />
    public void Disconnect(NetConnectionId connectionId)
    {
        if (_peers.TryGetValue(connectionId.Value, out PeerState? peer))
        {
            ScheduleTerminal(peer);
            DrainPendingCleanup();
        }
    }

    private static string FormatIceServer(IceServerConfig server)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(server.Url);
        if (string.IsNullOrEmpty(server.Username) && string.IsNullOrEmpty(server.Credential))
        {
            return server.Url;
        }

        int separator = server.Url.IndexOf(':', StringComparison.Ordinal);
        if (separator <= 0 || string.IsNullOrEmpty(server.Username) || string.IsNullOrEmpty(server.Credential))
        {
            throw new ArgumentException("TURN credentials require a TURN URL, username, and credential.", nameof(server));
        }

        return server.Url[..(separator + 1)] +
            Uri.EscapeDataString(server.Username) +
            ":" +
            Uri.EscapeDataString(server.Credential) +
            "@" +
            server.Url[(separator + 1)..];
    }

    private PeerState GetPeer(NetConnectionId connectionId) =>
        _peers.TryGetValue(connectionId.Value, out PeerState? peer)
            ? peer
            : throw new ArgumentException("The connection ID is not owned by this transport.", nameof(connectionId));

    private static void CreateDataChannel(PeerState peer, NetChannelKind kind)
    {
        int id;
        if (kind == NetChannelKind.Unreliable)
        {
            var initialization = new Native.DataChannelInit
            {
                Reliability = new Native.Reliability { Unordered = 1, Unreliable = 1, MaxRetransmits = 0 }
            };
            id = Native.CreateDataChannelEx(peer.PeerConnection, ((int)kind).ToString(System.Globalization.CultureInfo.InvariantCulture), ref initialization);
        }
        else
        {
            id = Native.CreateDataChannel(peer.PeerConnection, ((int)kind).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        CheckNative(id, "create DataChannel");
        AttachChannel(peer, id, kind);
    }

    private static void AttachChannel(PeerState peer, int channelId, NetChannelKind kind)
    {
        int index = (int)kind;
        bool accepted;
        lock (peer.Sync)
        {
            accepted = peer.Terminal == 0 && peer.Channels[index] == 0;
            if (accepted)
            {
                peer.Channels[index] = channelId;
            }
        }

        if (!accepted)
        {
            _ = Native.DeleteChannel(channelId);
            return;
        }

        Native.SetUserPointer(channelId, GCHandle.ToIntPtr(peer.Root));
        CheckNative(Native.SetClosedCallback(channelId, ClosedCallback), "register DataChannel closed callback");
        CheckNative(Native.SetMessageCallback(channelId, MessageCallback), "register DataChannel message callback");
        CheckNative(Native.SetOpenCallback(channelId, OpenCallback), "register DataChannel open callback");
        lock (peer.Sync)
        {
            peer.Open[index] |= Native.IsOpen(channelId);
        }

        TryEmitConnected(peer);
    }

    private static void OnLocalDescription(int peerConnection, IntPtr sdp, IntPtr type, IntPtr userPointer)
    {
        if (TryGetPeer(userPointer, out PeerState? peer))
        {
            string description = Marshal.PtrToStringUTF8(sdp) ?? string.Empty;
            string descriptionType = Marshal.PtrToStringUTF8(type) ?? string.Empty;
            SignalingMessageKind kind = descriptionType == "offer" ? SignalingMessageKind.Offer : SignalingMessageKind.Answer;
            peer.Owner._signals.Enqueue((peer.ConnectionId, kind, description, descriptionType));
        }
    }

    private static void OnLocalCandidate(int peerConnection, IntPtr candidate, IntPtr sdpMid, IntPtr userPointer)
    {
        if (TryGetPeer(userPointer, out PeerState? peer))
        {
            peer.Owner._signals.Enqueue((
                peer.ConnectionId,
                SignalingMessageKind.IceCandidate,
                Marshal.PtrToStringUTF8(candidate) ?? string.Empty,
                Marshal.PtrToStringUTF8(sdpMid) ?? string.Empty));
        }
    }

    private static void OnState(int peerConnection, int state, IntPtr userPointer)
    {
        if (!TryGetPeer(userPointer, out PeerState? peer))
        {
            return;
        }

        if (state == NativeStateConnected)
        {
            lock (peer.Sync)
            {
                peer.PeerConnected = 1;
            }

            TryEmitConnected(peer);
        }
        else if (state == 3)
        {
            lock (peer.Sync)
            {
                peer.PeerConnected = 0;
            }
        }
        else if (state is 4 or 5)
        {
            ScheduleTerminal(peer);
        }
    }

    private static void OnRemoteDataChannel(int peerConnection, int channelId, IntPtr userPointer)
    {
        if (!TryGetPeer(userPointer, out PeerState? peer))
        {
            _ = Native.DeleteChannel(channelId);
            return;
        }

        int size = Native.GetDataChannelLabel(channelId, IntPtr.Zero, 0);
        if (size <= 1 || size > 16)
        {
            _ = Native.DeleteChannel(channelId);
            return;
        }

        IntPtr labelBuffer = Marshal.AllocHGlobal(size);
        try
        {
            if (Native.GetDataChannelLabel(channelId, labelBuffer, size) <= 0 ||
                !int.TryParse(Marshal.PtrToStringUTF8(labelBuffer), out int channel) ||
                (uint)channel >= (uint)Enum.GetValues<NetChannelKind>().Length)
            {
                _ = Native.DeleteChannel(channelId);
                return;
            }

            try
            {
                AttachChannel(peer, channelId, (NetChannelKind)channel);
            }
            catch (InvalidOperationException)
            {
                ScheduleTerminal(peer);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(labelBuffer);
        }
    }

    private static void OnData(int channelId, IntPtr message, int size, IntPtr userPointer)
    {
        if (size < 0 || message == IntPtr.Zero && size != 0 ||
            !TryGetPeer(userPointer, out PeerState? peer) || Volatile.Read(ref peer.Owner._disposed) != 0 ||
            !peer.Owner._pool.TryRent(out PacketBuffer buffer))
        {
            return;
        }

        int channel = Array.IndexOf(peer.Channels, channelId);
        if (channel < 0 || size > buffer.Capacity)
        {
            buffer.Release();
            return;
        }

        unsafe
        {
            new ReadOnlySpan<byte>((void*)message, size).CopyTo(buffer.BufferSpan);
        }

        lock (peer.Sync)
        {
            if (peer.Terminal != 0)
            {
                buffer.Release();
                return;
            }

            peer.Owner._events.Enqueue(new NetTransportEvent(
                NetTransportEventKind.Data,
                peer.ConnectionId,
                (NetChannelKind)channel,
                buffer.WithLength(size)));
        }
    }

    private static void OnClosed(int channelId, IntPtr userPointer)
    {
        if (TryGetPeer(userPointer, out PeerState? peer))
        {
            ScheduleTerminal(peer);
        }
    }

    private static void OnOpen(int channelId, IntPtr userPointer)
    {
        if (!TryGetPeer(userPointer, out PeerState? peer))
        {
            return;
        }

        int channel = Array.IndexOf(peer.Channels, channelId);
        if (channel >= 0)
        {
            lock (peer.Sync)
            {
                peer.Open[channel] = true;
            }

            TryEmitConnected(peer);
        }
    }

    private static void TryEmitConnected(PeerState peer)
    {
        lock (peer.Sync)
        {
            if (peer.Terminal != 0 || peer.PeerConnected == 0 || peer.Connected != 0 ||
                Array.Exists(peer.Open, isOpen => !isOpen))
            {
                return;
            }

            peer.Connected = 1;
            peer.Owner._events.Enqueue(new NetTransportEvent(NetTransportEventKind.Connected, peer.ConnectionId));
        }
    }

    private static void ScheduleTerminal(PeerState peer)
    {
        lock (peer.Sync)
        {
            if (peer.Terminal != 0)
            {
                return;
            }

            Volatile.Write(ref peer.Terminal, 1);
            if (peer.Connected != 0)
            {
                peer.Owner._events.Enqueue(new NetTransportEvent(NetTransportEventKind.Disconnected, peer.ConnectionId));
            }

            peer.Owner._pendingCleanup.Enqueue(peer);
        }
    }

    private void DrainPendingCleanup()
    {
        while (_pendingCleanup.TryDequeue(out PeerState? peer))
        {
            _peers.TryRemove(peer.ConnectionId.Value, out _);
            CleanupPeer(peer);
        }
    }

    private static void CleanupPeer(PeerState peer)
    {
        if (Interlocked.Exchange(ref peer.CleanupStarted, 1) != 0)
        {
            return;
        }

        lock (peer.Sync)
        {
            Volatile.Write(ref peer.Terminal, 1);
        }

        // Native deletes wait for callbacks. Drain peer callbacks before enumerating
        // channels, and keep their shared user pointer alive until all have returned.
        _ = Native.DeletePeerConnection(peer.PeerConnection);
        foreach (int channel in peer.Channels)
        {
            if (channel != 0)
            {
                _ = Native.DeleteChannel(channel);
            }
        }

        if (peer.Root.IsAllocated)
        {
            peer.Root.Free();
        }
    }

    private static bool TryGetPeer(IntPtr pointer, [NotNullWhen(true)] out PeerState? peer)
    {
        peer = pointer == IntPtr.Zero ? null : GCHandle.FromIntPtr(pointer).Target as PeerState;
        return peer is not null &&
            Volatile.Read(ref peer.Owner._disposed) == 0 &&
            Volatile.Read(ref peer.Terminal) == 0;
    }

    private static void CheckNative(int result, string operation)
    {
        if (result < NativeSuccess)
        {
            throw new InvalidOperationException($"libdatachannel failed to {operation} (error {result}).");
        }
    }

#pragma warning restore AIBOU034

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        foreach (PeerState peer in _peers.Values)
        {
            _peers.TryRemove(peer.ConnectionId.Value, out _);
            CleanupPeer(peer);
        }

        _peers.Clear();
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

    [SuppressMessage("Globalization", "CA2101:Specify marshaling for P/Invoke string arguments", Justification = "The C API requires UTF-8 and every string parameter explicitly uses LPUTF8Str.")]
    private static class Native
    {
        private const string Library = "datachannel";

        [StructLayout(LayoutKind.Sequential)]
        internal struct Configuration
        {
            public IntPtr IceServers;
            public int IceServersCount;
            public IntPtr ProxyServer;
            public IntPtr BindAddress;
            public int CertificateType;
            public int IceTransportPolicy;
            public byte EnableIceTcp;
            public byte EnableIceUdpMux;
            public byte DisableAutoNegotiation;
            public byte ForceMediaTransport;
            public ushort PortRangeBegin;
            public ushort PortRangeEnd;
            public int Mtu;
            public int MaxMessageSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Reliability
        {
            public byte Unordered;
            public byte Unreliable;
            public uint MaxPacketLifeTime;
            public uint MaxRetransmits;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct DataChannelInit
        {
            public Reliability Reliability;
            public IntPtr Protocol;
            public byte Negotiated;
            public byte ManualStream;
            public ushort Stream;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate void DescriptionCallback(int id, IntPtr sdp, IntPtr type, IntPtr userPointer);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate void CandidateCallback(int id, IntPtr candidate, IntPtr sdpMid, IntPtr userPointer);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate void StateCallback(int id, int state, IntPtr userPointer);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate void DataChannelCallback(int id, int channel, IntPtr userPointer);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate void MessageCallback(int id, IntPtr message, int size, IntPtr userPointer);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate void OpenCallback(int id, IntPtr userPointer);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "rtcCreatePeerConnection")]
        internal static extern int CreatePeerConnection(ref Configuration configuration);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "rtcSetUserPointer")]
        internal static extern void SetUserPointer(int id, IntPtr userPointer);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "rtcSetLocalDescriptionCallback")]
        internal static extern int SetLocalDescriptionCallback(int id, DescriptionCallback callback);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "rtcSetLocalCandidateCallback")]
        internal static extern int SetLocalCandidateCallback(int id, CandidateCallback callback);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "rtcSetStateChangeCallback")]
        internal static extern int SetStateChangeCallback(int id, StateCallback callback);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "rtcSetDataChannelCallback")]
        internal static extern int SetDataChannelCallback(int id, DataChannelCallback callback);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "rtcSetMessageCallback")]
        internal static extern int SetMessageCallback(int id, MessageCallback callback);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "rtcSetOpenCallback")]
        internal static extern int SetOpenCallback(int id, OpenCallback callback);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "rtcCreateDataChannel")]
        internal static extern int CreateDataChannel(int peerConnection, [MarshalAs(UnmanagedType.LPUTF8Str)] string label);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "rtcCreateDataChannelEx")]
        internal static extern int CreateDataChannelEx(int peerConnection, [MarshalAs(UnmanagedType.LPUTF8Str)] string label, ref DataChannelInit initialization);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "rtcGetDataChannelLabel")]
        internal static extern int GetDataChannelLabel(int channel, IntPtr buffer, int size);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "rtcIsOpen")]
        [return: MarshalAs(UnmanagedType.I1)]
        internal static extern bool IsOpen(int channel);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "rtcSetLocalDescription")]
        internal static extern int SetLocalDescription(int peerConnection, [MarshalAs(UnmanagedType.LPUTF8Str)] string type);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "rtcSetRemoteDescription")]
        internal static extern int SetRemoteDescription(int peerConnection, [MarshalAs(UnmanagedType.LPUTF8Str)] string sdp, [MarshalAs(UnmanagedType.LPUTF8Str)] string type);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "rtcAddRemoteCandidate")]
        internal static extern int AddRemoteCandidate(int peerConnection, [MarshalAs(UnmanagedType.LPUTF8Str)] string candidate, [MarshalAs(UnmanagedType.LPUTF8Str)] string? sdpMid);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "rtcSendMessage")]
        internal static extern int SendMessage(int channel, IntPtr message, int size);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "rtcSetClosedCallback")]
        internal static extern int SetClosedCallback(int channel, OpenCallback callback);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "rtcDelete")]
        internal static extern int DeleteChannel(int channel);

        [DllImport(Library, CallingConvention = CallingConvention.Cdecl, EntryPoint = "rtcDeletePeerConnection")]
        internal static extern int DeletePeerConnection(int peerConnection);
    }
}
