using System.Text;

namespace Lncp.Protocol;

/// <summary>
/// The UDP broadcast sent by the Initiator to discover a Recipient.
///
/// Wire format (UTF-8, CRLF line endings):
///
///     LNCP/1.0 DISCOVER
///     Request-Id: &lt;uuid&gt;
///     Recipient: &lt;nickname&gt;
///     Deadline: &lt;unix-milliseconds&gt;
///     Tcp-Port: &lt;port&gt;
///     &lt;blank line&gt;
///
/// </summary>
public sealed class DiscoveryMessage
{
    public const string Verb = "DISCOVER";

    public required Guid RequestId { get; init; }
    public required string Recipient { get; init; }
    public required DateTimeOffset Deadline { get; init; }
    public required int TcpPort { get; init; }

    public bool IsExpired => DateTimeOffset.UtcNow > Deadline;

    public byte[] Serialize()
    {
        var sb = new StringBuilder();
        sb.Append(ProtocolConstants.ProtocolToken).Append(' ').Append(Verb).Append(ProtocolConstants.Crlf);
        sb.Append("Request-Id: ").Append(RequestId.ToString("D")).Append(ProtocolConstants.Crlf);
        sb.Append("Recipient: ").Append(Recipient).Append(ProtocolConstants.Crlf);
        sb.Append("Deadline: ").Append(Deadline.ToUnixTimeMilliseconds()).Append(ProtocolConstants.Crlf);
        sb.Append("Tcp-Port: ").Append(TcpPort).Append(ProtocolConstants.Crlf);
        sb.Append(ProtocolConstants.Crlf);
        return ProtocolConstants.Encoding.GetBytes(sb.ToString());
    }

    /// <summary>
    /// Parses a received datagram. Returns false (without throwing) for any malformed
    /// or unrelated datagram so callers can simply ignore non-LNCP traffic.
    /// </summary>
    public static bool TryParse(byte[] data, int length, out DiscoveryMessage? message)
    {
        message = null;
        string text;
        try
        {
            text = ProtocolConstants.Encoding.GetString(data, 0, length);
        }
        catch
        {
            return false;
        }

        var lines = text.Split(ProtocolConstants.Crlf);
        if (lines.Length == 0)
            return false;

        var requestLine = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (requestLine.Length != 2)
            return false;
        if (requestLine[0] != ProtocolConstants.ProtocolToken || requestLine[1] != Verb)
            return false;

        var headers = HeaderParser.Parse(lines, startIndex: 1);

        if (!headers.TryGetValue("request-id", out var idStr) || !Guid.TryParse(idStr, out var id))
            return false;
        if (!headers.TryGetValue("recipient", out var recipient) || string.IsNullOrWhiteSpace(recipient))
            return false;
        if (!headers.TryGetValue("deadline", out var deadlineStr) || !long.TryParse(deadlineStr, out var deadlineMs))
            return false;
        if (!headers.TryGetValue("tcp-port", out var portStr) || !int.TryParse(portStr, out var port))
            return false;
        if (port is < 1 or > 65535)
            return false;

        message = new DiscoveryMessage
        {
            RequestId = id,
            Recipient = recipient,
            Deadline = DateTimeOffset.FromUnixTimeMilliseconds(deadlineMs),
            TcpPort = port
        };
        return true;
    }
}
