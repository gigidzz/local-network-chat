using System.Net;
using System.Net.Sockets;
using Lncp.Protocol;

// =============================================================================
// LNCP Recipient
//
//   1. Listens for UDP DISCOVER broadcasts.
//   2. When one names this Recipient's nickname (and is not expired), optionally
//      asks the user to accept, then connects back to the Initiator over TCP.
//   3. Sends the handshake (HSK) carrying the request UUID and waits for the
//      Initiator's accept/reject (HSR).
//   4. On accept, runs the stop-and-wait chat (Recipient speaks first).
//
// Usage:
//   dotnet run --project src/Lncp.Recipient -- <my-nickname> [--auto]
//     --auto   accept matching requests without prompting
// =============================================================================

var settings = RecipientSettings.Parse(args);
Console.WriteLine($"[recipient] My nickname: '{settings.Nickname}'");
Console.WriteLine($"[recipient] Listening for discovery broadcasts on UDP {settings.DiscoveryPort}...");
if (settings.AutoAccept)
    Console.WriteLine("[recipient] Auto-accept is ON.");

using var udp = new UdpClient();
udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
udp.Client.Bind(new IPEndPoint(IPAddress.Any, settings.DiscoveryPort));

while (true)
{
    var result = await udp.ReceiveAsync();
    var senderIp = result.RemoteEndPoint.Address;

    if (!DiscoveryMessage.TryParse(result.Buffer, result.Buffer.Length, out var discovery) || discovery is null)
    {
        // Not an LNCP datagram, or malformed — ignore quietly.
        continue;
    }

    if (!string.Equals(discovery.Recipient, settings.Nickname, StringComparison.Ordinal))
    {
        Console.WriteLine($"[recipient] Ignoring request for '{discovery.Recipient}' (not me).");
        continue;
    }

    Console.WriteLine();
    Console.WriteLine($"[recipient] Discovery from {senderIp} for me!");
    Console.WriteLine($"            Request-Id: {discovery.RequestId}");
    Console.WriteLine($"            TCP port:   {discovery.TcpPort}");
    Console.WriteLine($"            Deadline:   {discovery.Deadline.ToLocalTime():HH:mm:ss}");

    if (discovery.IsExpired)
    {
        Console.WriteLine("[recipient] Request already expired. Ignoring.");
        continue;
    }

    if (!settings.AutoAccept && !AskUserToAccept())
    {
        Console.WriteLine("[recipient] Declined. Continuing to listen.");
        continue;
    }

    await ConnectAndChatAsync(senderIp, discovery, settings);
    Console.WriteLine("[recipient] Back to listening for new requests...");
}

// =============================================================================
// Connection + handshake
// =============================================================================

static async Task ConnectAndChatAsync(IPAddress initiatorIp, DiscoveryMessage discovery, RecipientSettings settings)
{
    using var client = new TcpClient();
    try
    {
        await client.ConnectAsync(initiatorIp, discovery.TcpPort);
    }
    catch (SocketException ex)
    {
        Console.WriteLine($"[recipient] Could not connect to initiator: {ex.Message}");
        return;
    }

    Console.WriteLine($"[recipient] Connected to initiator at {initiatorIp}:{discovery.TcpPort}.");
    using var channel = new MessageChannel(client.GetStream());

    // Step 3: send the handshake carrying the UUID.
    await channel.SendAsync(seq => TcpMessage.Handshake(discovery.RequestId, seq));
    Console.WriteLine("[recipient] Handshake sent. Waiting for response...");

    TcpMessage? response;
    try
    {
        response = await channel.ReceiveAsync();
    }
    catch (ProtocolException ex)
    {
        Console.WriteLine($"[recipient] Protocol error during handshake: {ex.Message}");
        return;
    }

    if (response is null || response.Type != MessageType.Hsr)
    {
        Console.WriteLine("[recipient] No valid handshake response. Aborting.");
        return;
    }

    if (response.Status != HandshakeStatus.Accept)
    {
        Console.WriteLine($"[recipient] Connection rejected by initiator" +
                          (string.IsNullOrEmpty(response.Reason) ? "." : $": {response.Reason}."));
        return;
    }

    Console.WriteLine("[recipient] Handshake accepted!");

    // Step 4: chat. The Initiator just sent ACCEPT, so the Recipient speaks first.
    var chat = new ConsoleChatSession(channel, settings.Nickname, "initiator");
    try
    {
        await chat.RunAsync(startSending: true);
    }
    catch (ProtocolException ex)
    {
        Console.WriteLine($"[recipient] Protocol error during chat: {ex.Message}");
    }
}

static bool AskUserToAccept()
{
    Console.Write("[recipient] Accept this connection? [y/N] ");
    var answer = Console.ReadLine();
    return answer is not null && (answer.Trim().Equals("y", StringComparison.OrdinalIgnoreCase) ||
                                  answer.Trim().Equals("yes", StringComparison.OrdinalIgnoreCase));
}

internal sealed record RecipientSettings(string Nickname, bool AutoAccept, int DiscoveryPort)
{
    public static RecipientSettings Parse(string[] args)
    {
        var positional = args.Where(a => !a.StartsWith("--")).ToArray();
        if (positional.Length < 1)
        {
            Console.Error.WriteLine("Usage: Lncp.Recipient <my-nickname> [--auto]");
            Environment.Exit(1);
        }

        var nickname = positional[0];
        var auto = args.Contains("--auto");
        return new RecipientSettings(nickname, auto, ProtocolConstants.DiscoveryPort);
    }
}
