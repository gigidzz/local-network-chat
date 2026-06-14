using System.Text;

namespace Lncp.Protocol;

/// <summary>
/// A single LNCP message exchanged over the established TCP connection.
///
/// Wire format (UTF-8 header section, CRLF line endings, raw UTF-8 body):
///
///     LNCP/1.0 &lt;TYPE&gt;
///     Seq: &lt;n&gt;
///     [Request-Id: &lt;uuid&gt;]      (HSK only)
///     [Status: ACCEPT|REJECT]    (HSR only)
///     [Reason: &lt;text&gt;]          (HSR REJECT only, optional)
///     Content-Length: &lt;bytes&gt;
///     &lt;blank line&gt;
///     &lt;body bytes&gt;
///
/// The header section ends at the first blank line; exactly Content-Length bytes
/// of body follow. This self-describing framing lets the reader find message
/// boundaries on a stream connection.
/// </summary>
public sealed class TcpMessage
{
    public required MessageType Type { get; init; }

    /// <summary>Monotonic sequence number assigned by the sender (for logging/correlation).</summary>
    public int Seq { get; init; }

    /// <summary>Present on HSK messages: the UUID from the discovery request.</summary>
    public Guid? RequestId { get; init; }

    /// <summary>Present on HSR messages: accept or reject.</summary>
    public HandshakeStatus? Status { get; init; }

    /// <summary>Optional human-readable reason, mainly for HSR REJECT and CLS.</summary>
    public string? Reason { get; init; }

    /// <summary>UTF-8 text body (used by TXT messages; empty otherwise).</summary>
    public string Body { get; init; } = string.Empty;

    public byte[] Serialize()
    {
        var bodyBytes = ProtocolConstants.Encoding.GetBytes(Body);

        var sb = new StringBuilder();
        sb.Append(ProtocolConstants.ProtocolToken).Append(' ').Append(Type.ToToken()).Append(ProtocolConstants.Crlf);
        sb.Append("Seq: ").Append(Seq).Append(ProtocolConstants.Crlf);
        if (RequestId is { } id)
            sb.Append("Request-Id: ").Append(id.ToString("D")).Append(ProtocolConstants.Crlf);
        if (Status is { } status)
            sb.Append("Status: ").Append(status.ToToken()).Append(ProtocolConstants.Crlf);
        if (!string.IsNullOrEmpty(Reason))
            sb.Append("Reason: ").Append(Reason.Replace("\r", " ").Replace("\n", " ")).Append(ProtocolConstants.Crlf);
        sb.Append("Content-Length: ").Append(bodyBytes.Length).Append(ProtocolConstants.Crlf);
        sb.Append(ProtocolConstants.Crlf);

        var headerBytes = ProtocolConstants.Encoding.GetBytes(sb.ToString());
        var frame = new byte[headerBytes.Length + bodyBytes.Length];
        Buffer.BlockCopy(headerBytes, 0, frame, 0, headerBytes.Length);
        Buffer.BlockCopy(bodyBytes, 0, frame, headerBytes.Length, bodyBytes.Length);
        return frame;
    }

    // Convenience factory methods --------------------------------------------------

    public static TcpMessage Handshake(Guid requestId, int seq) => new()
    {
        Type = MessageType.Hsk,
        RequestId = requestId,
        Seq = seq
    };

    public static TcpMessage Accept(int seq) => new()
    {
        Type = MessageType.Hsr,
        Status = HandshakeStatus.Accept,
        Seq = seq
    };

    public static TcpMessage Reject(string reason, int seq) => new()
    {
        Type = MessageType.Hsr,
        Status = HandshakeStatus.Reject,
        Reason = reason,
        Seq = seq
    };

    public static TcpMessage Text(string body, int seq) => new()
    {
        Type = MessageType.Txt,
        Body = body,
        Seq = seq
    };

    public static TcpMessage Close(int seq, string? reason = null) => new()
    {
        Type = MessageType.Cls,
        Reason = reason,
        Seq = seq
    };
}
