namespace Lncp.Protocol;

/// <summary>
/// Drives the post-handshake chat over an established <see cref="MessageChannel"/>.
///
/// LNCP operates in simplex, stop-and-wait mode: a side may only send when it is
/// its turn, and every message must be answered before the next one is sent. The
/// turn alternates after each TXT. Either side may send a CLS on its turn to end
/// the conversation; the peer answers with its own CLS and both sides tear down.
/// </summary>
public sealed class ConsoleChatSession
{
    private readonly MessageChannel _channel;
    private readonly string _localName;
    private readonly string _remoteName;

    public ConsoleChatSession(MessageChannel channel, string localName, string remoteName)
    {
        _channel = channel;
        _localName = localName;
        _remoteName = remoteName;
    }

    /// <param name="startSending">
    /// True if this side speaks first after the handshake; false if it waits for the
    /// peer's first message.
    /// </param>
    public async Task RunAsync(bool startSending, CancellationToken ct = default)
    {
        Console.WriteLine();
        Console.WriteLine("=== Chat started. Type a message and press Enter. Type /quit to close. ===");
        var myTurn = startSending;

        while (!ct.IsCancellationRequested)
        {
            if (myTurn)
            {
                Console.Write($"{_localName} > ");
                var input = Console.ReadLine();
                if (input is null || input.Trim() == "/quit")
                {
                    await _channel.SendAsync(seq => TcpMessage.Close(seq, "user requested close"), ct).ConfigureAwait(false);
                    await WaitForCloseAck(ct).ConfigureAwait(false);
                    Console.WriteLine("Connection closed.");
                    return;
                }

                await _channel.SendAsync(seq => TcpMessage.Text(input, seq), ct).ConfigureAwait(false);
                myTurn = false;
            }
            else
            {
                Console.WriteLine($"(waiting for {_remoteName}...)");
                var message = await _channel.ReceiveAsync(ct).ConfigureAwait(false);
                if (message is null)
                {
                    Console.WriteLine($"{_remoteName} disconnected.");
                    return;
                }

                switch (message.Type)
                {
                    case MessageType.Txt:
                        Console.WriteLine($"{_remoteName} > {message.Body}");
                        myTurn = true;
                        break;

                    case MessageType.Cls:
                        Console.WriteLine($"{_remoteName} closed the connection" +
                                          (string.IsNullOrEmpty(message.Reason) ? "." : $" ({message.Reason})."));
                        await _channel.SendAsync(seq => TcpMessage.Close(seq, "close acknowledged"), ct).ConfigureAwait(false);
                        return;

                    default:
                        Console.WriteLine($"[protocol] Ignoring unexpected {message.Type.ToToken()} during chat.");
                        break;
                }
            }
        }
    }

    private async Task WaitForCloseAck(CancellationToken ct)
    {
        try
        {
            var reply = await _channel.ReceiveAsync(ct).ConfigureAwait(false);
            if (reply is { Type: MessageType.Cls })
                Console.WriteLine($"{_remoteName} acknowledged close.");
        }
        catch (Exception ex) when (ex is ProtocolException or System.IO.IOException)
        {
            // Peer may have dropped the socket immediately; treat as closed.
        }
    }
}
