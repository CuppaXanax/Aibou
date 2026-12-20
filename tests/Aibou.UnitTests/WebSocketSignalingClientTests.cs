using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Aibou.Networking;
using Xunit;

namespace Aibou.UnitTests;

public sealed class WebSocketSignalingClientTests
{
    [Fact]
    public async Task WebSocketSignalingClient_JoinsRequestsTurnCredentialsAndRoutesSignaling()
    {
        int port = GetFreePort();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        Task server = RunSignalingServerAsync(listener);

        using var client = new WebSocketSignalingClient();
        await client.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/"), "room-a", "external-auth-token");
        Assert.Equal("peer-local", client.LocalPeerId);
        Assert.True(client.IsConnected);

        TurnCredential credential = await client.RequestTurnCredentialAsync();
        Assert.Equal("temporary-user", credential.Username);
        Assert.Equal("temporary-password", credential.Password);
        Assert.Equal("turns:relay.example.test:5349", credential.RelayUrl);

        await client.SendAsync(new SignalingMessage(SignalingMessageKind.Offer, "peer-local", "peer-remote", "sdp-offer"));
        await server.WaitAsync(TimeSpan.FromSeconds(5));

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        SignalingMessage received;
        while (!client.TryDequeueMessage(out received))
        {
            await Task.Delay(1, timeout.Token);
        }

        Assert.Equal(SignalingMessageKind.Answer, received.Kind);
        Assert.Equal("peer-remote", received.SenderPeerId);
        Assert.Equal("peer-local", received.TargetPeerId);
        Assert.Equal("sdp-answer", received.Payload);
        Assert.Equal("audio-mid", received.Metadata);
    }

    private static async Task RunSignalingServerAsync(HttpListener listener)
    {
        HttpListenerContext context = await listener.GetContextAsync();
        using WebSocket socket = (await context.AcceptWebSocketAsync(null)).WebSocket;
        using JsonDocument join = await ReceiveJsonAsync(socket);
        Assert.Equal("join", join.RootElement.GetProperty("kind").GetString());
        Assert.Equal("room-a", join.RootElement.GetProperty("sessionId").GetString());
        Assert.Equal("external-auth-token", join.RootElement.GetProperty("authToken").GetString());
        await SendJsonAsync(socket, """{"kind":"joined","peerId":"peer-local"}""");

        using JsonDocument turnRequest = await ReceiveJsonAsync(socket);
        Assert.Equal("turn-credential-request", turnRequest.RootElement.GetProperty("kind").GetString());
        await SendJsonAsync(socket, $$"""{"kind":"turn-credential","username":"temporary-user","password":"temporary-password","expiresAtUtc":"{{DateTimeOffset.UtcNow.AddMinutes(5):O}}","relayUrl":"turns:relay.example.test:5349"}""");

        using JsonDocument signaling = await ReceiveJsonAsync(socket);
        Assert.Equal("signal", signaling.RootElement.GetProperty("kind").GetString());
        Assert.Equal("sdp-offer", signaling.RootElement.GetProperty("payload").GetString());
        Assert.Equal((int)SignalingMessageKind.Offer, signaling.RootElement.GetProperty("messageKind").GetInt32());
        await SendJsonAsync(socket, $$"""{"kind":"signal","senderPeerId":"peer-remote","targetPeerId":"peer-local","messageKind":{{(int)SignalingMessageKind.Answer}},"payload":"sdp-answer","metadata":"audio-mid"}""");
    }

    private static async Task<JsonDocument> ReceiveJsonAsync(WebSocket socket)
    {
        byte[] buffer = new byte[4096];
        ValueWebSocketReceiveResult result = await socket.ReceiveAsync(buffer.AsMemory(), CancellationToken.None);
        return JsonDocument.Parse(buffer.AsMemory(0, result.Count));
    }

    private static Task SendJsonAsync(WebSocket socket, string json) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None);

    private static int GetFreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }
}
