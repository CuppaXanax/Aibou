using System.Runtime.InteropServices.JavaScript;
using Aibou.Networking;
using Aibou.Networking.Web;

public static partial class ProductionProbe
{
    [JSExport]
    public static async Task CheckWebRtc()
    {
        using var offerer = await BrowserWebRtcNetTransport.CreateAsync([]);
        using var answerer = await BrowserWebRtcNetTransport.CreateAsync([]);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var delivered = new HashSet<(byte, NetChannelKind)>();
        var channels = Enum.GetValues<NetChannelKind>();
        offerer.CreateOffer();
        while (delivered.Count != 2 * channels.Length)
        {
            Pump(offerer, answerer, 1, 2);
            Pump(answerer, offerer, 2, 1);
            await Task.Delay(10, deadline.Token);
        }

        var peer = new NetConnectionId(1);
        offerer.Disconnect(peer);
        offerer.Disconnect(peer);
        if (!offerer.TryPollEvent(out var closed) || closed.Kind != NetTransportEventKind.Disconnected ||
            offerer.TryPollEvent(out _) || offerer.TrySend(peer, NetChannelKind.Control, [1]))
        {
            throw new InvalidOperationException("Local disconnect must end delivery and notify exactly once.");
        }

        while (!answerer.TryPollEvent(out var item) || item.Kind != NetTransportEventKind.Disconnected)
        {
            await Task.Delay(10, deadline.Token);
        }

        void Pump(BrowserWebRtcNetTransport local, BrowserWebRtcNetTransport remote, byte sender, byte expected)
        {
            while (local.TryDequeueLocalSignal(out var kind, out var payload, out var metadata))
            {
                if (kind == SignalingMessageKind.IceCandidate)
                {
                    remote.AddIceCandidate(payload, metadata);
                }
                else
                {
                    remote.SetRemoteDescription(metadata, payload);
                }
            }

            while (local.TryPollEvent(out var item))
            {
                if (item.Kind == NetTransportEventKind.Connected)
                {
                    foreach (var channel in channels)
                    {
                        if (!local.TrySend(item.ConnectionId, channel, [sender, (byte)channel, 255]))
                        {
                            throw new InvalidOperationException($"Connected before {channel} could send.");
                        }
                    }
                }
                else if (item.Kind == NetTransportEventKind.Data)
                {
                    try
                    {
                        if (!item.Packet.Payload.SequenceEqual((ReadOnlySpan<byte>)[expected, (byte)item.Channel, 255]))
                        {
                            throw new InvalidOperationException("WebRTC payload or channel mismatch.");
                        }

                        delivered.Add((expected, item.Channel));
                    }
                    finally
                    {
                        item.Packet.Release();
                    }
                }
            }
        }
    }
}
