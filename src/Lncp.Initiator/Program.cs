using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Lncp.Protocol;

// =============================================================================
// LNCP Initiator
//
//   1. Broadcasts a UDP DISCOVER datagram naming the desired Recipient.
//   2. Listens on a TCP port for the Recipient to connect back.
//   3. Verifies the Recipient's handshake (UUID match + deadline not expired).
//   4. Accepts or rejects, then runs the stop-and-wait chat.
//
// Usage:
//   dotnet run --project src/Lncp.Initiator -- <recipient-nickname> [deadlineSeconds] [tcpPort]
// =============================================================================

var settings = InitiatorSettings.Parse(args);
Console.WriteLine($"[initiator] My name: {settings.LocalName}");
Console.WriteLine($"[initiator] Looking for recipient: '{settings.RecipientName}'");

// --- Start the TCP listener first so the advertised port is real and ready. ----
var listener = new TcpListener(IPAddress.Any, settings.TcpPort);
listener.Start();
var boundPort = ((IPEndPoint)listener.LocalEndpoint).Port;

var requestId = Guid.NewGuid();
var deadline = DateTimeOffset.UtcNow.AddSeconds(settings.DeadlineSeconds);

var discovery = new DiscoveryMessage
{
    RequestId = requestId,
    Recipient = settings.RecipientName,
    Deadline = deadline,
    TcpPort = boundPort
};

Console.WriteLine($"[initiator] Request-Id: {requestId}");
Console.WriteLine($"[initiator] Listening on TCP port {boundPort}");
Console.WriteLine($"[initiator] Deadline: {deadline.ToLocalTime():HH:mm:ss} ({settings.DeadlineSeconds}s from now)");

// --- Broadcast the discovery datagram. ----------------------------------------
BroadcastDiscovery(discovery, settings.DiscoveryPort);
Console.WriteLine("[initiator] Broadcast sent. Waiting for a recipient to connect...");

// --- Wait for an inbound TCP connection until the deadline. --------------------
using var deadlineCts = new CancellationTokenSource(deadline - DateTimeOffset.UtcNow);
TcpClient client;
try
{
    client = await listener.AcceptTcpClientAsync(deadlineCts.Token);
}
catch (OperationCanceledException)
{
    Console.WriteLine("[initiator] Deadline expired with no connection. Giving up.");
    listener.Stop();
    return;
}
finally
{
    // Stop accepting further connections; we serve a single conversation.
}

listener.Stop();
var remoteEndpoint = client.Client.RemoteEndPoint;
Console.WriteLine($"[initiator] Connection from {remoteEndpoint}.");

using var channel = new MessageChannel(client.GetStream());

// --- Step 3: receive and verify the handshake. --------------------------------
var hsk = await channel.ReceiveAsync();
if (hsk is null || hsk.Type != MessageType.Hsk)
{
    Console.WriteLine("[initiator] Expected a handshake (HSK) message but got none. Closing.");
    await channel.SendAsync(seq => TcpMessage.Reject("expected handshake", seq));
    client.Close();
    return;
}

if (hsk.RequestId != requestId)
{
    Console.WriteLine($"[initiator] Handshake UUID '{hsk.RequestId}' does not match our request. Rejecting.");
    await channel.SendAsync(seq => TcpMessage.Reject("unknown-request", seq));
    client.Close();
    return;
}

if (DateTimeOffset.UtcNow > deadline)
{
    Console.WriteLine("[initiator] Handshake arrived after the deadline. Rejecting.");
    await channel.SendAsync(seq => TcpMessage.Reject("deadline-expired", seq));
    client.Close();
    return;
}

Console.WriteLine("[initiator] Handshake valid. Accepting connection.");
await channel.SendAsync(seq => TcpMessage.Accept(seq));

// --- Step 4: chat. The Initiator just spoke (ACCEPT), so the peer speaks first. -
var chat = new ConsoleChatSession(channel, settings.LocalName, settings.RecipientName);
await chat.RunAsync(startSending: false);

client.Close();
Console.WriteLine("[initiator] Done.");
return;

// =============================================================================
// Helpers
// =============================================================================

static void BroadcastDiscovery(DiscoveryMessage message, int discoveryPort)
{
    using var udp = new UdpClient { EnableBroadcast = true };
    var bytes = message.Serialize();

    // macOS often rejects the global 255.255.255.255 broadcast with "No route to
    // host", so we send to each interface's *directed* broadcast address. We also
    // include the loopback broadcast so two peers on the same machine (and offline
    // testing) work. Failures on individual targets are ignored.
    var targets = GetBroadcastTargets();
    var sentAny = false;
    foreach (var target in targets)
    {
        try
        {
            udp.Send(bytes, bytes.Length, new IPEndPoint(target, discoveryPort));
            sentAny = true;
        }
        catch (SocketException)
        {
            // Interface not usable for broadcast right now — try the others.
        }
    }

    if (!sentAny)
        Console.WriteLine("[initiator] Warning: could not send the discovery broadcast on any interface.");
}

static IEnumerable<IPAddress> GetBroadcastTargets()
{
    // Loopback-directed broadcast covers same-host peers and offline testing.
    yield return IPAddress.Parse("127.255.255.255");

    foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
    {
        if (nic.OperationalStatus != OperationalStatus.Up)
            continue;

        foreach (var ua in nic.GetIPProperties().UnicastAddresses)
        {
            if (ua.Address.AddressFamily != AddressFamily.InterNetwork)
                continue;
            if (IPAddress.IsLoopback(ua.Address) || ua.IPv4Mask is null)
                continue;

            var ip = ua.Address.GetAddressBytes();
            var mask = ua.IPv4Mask.GetAddressBytes();
            var directed = new byte[4];
            for (var i = 0; i < 4; i++)
                directed[i] = (byte)(ip[i] | ~mask[i]);
            yield return new IPAddress(directed);
        }
    }
}

internal sealed record InitiatorSettings(
    string RecipientName,
    int DeadlineSeconds,
    int TcpPort,
    int DiscoveryPort,
    string LocalName)
{
    public static InitiatorSettings Parse(string[] args)
    {
        if (args.Length < 1)
        {
            Console.Error.WriteLine(
                "Usage: Lncp.Initiator <recipient-nickname> [deadlineSeconds] [tcpPort]");
            Environment.Exit(1);
        }

        var recipient = args[0];
        var deadline = args.Length > 1 && int.TryParse(args[1], out var d) ? d : 30;
        var tcpPort = args.Length > 2 && int.TryParse(args[2], out var p) ? p : 0; // 0 => OS-assigned
        var localName = Environment.UserName;

        return new InitiatorSettings(recipient, deadline, tcpPort,
            ProtocolConstants.DiscoveryPort, localName);
    }
}
