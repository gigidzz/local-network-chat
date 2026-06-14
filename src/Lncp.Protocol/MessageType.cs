namespace Lncp.Protocol;

/// <summary>
/// The type prefix carried by every TCP message. These are the four message
/// purposes required by the protocol specification.
/// </summary>
public enum MessageType
{
    /// <summary>Handshaking message (Recipient -> Initiator), carries the request UUID.</summary>
    Hsk,

    /// <summary>Handshaking response message (Initiator -> Recipient), accept or reject.</summary>
    Hsr,

    /// <summary>Text message (chat payload).</summary>
    Txt,

    /// <summary>Connection close request.</summary>
    Cls
}

/// <summary>Result carried by a handshaking-response (HSR) message.</summary>
public enum HandshakeStatus
{
    Accept,
    Reject
}

public static class MessageTypeExtensions
{
    public static string ToToken(this MessageType type) => type switch
    {
        MessageType.Hsk => "HSK",
        MessageType.Hsr => "HSR",
        MessageType.Txt => "TXT",
        MessageType.Cls => "CLS",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown message type")
    };

    public static bool TryParse(string token, out MessageType type)
    {
        switch (token)
        {
            case "HSK": type = MessageType.Hsk; return true;
            case "HSR": type = MessageType.Hsr; return true;
            case "TXT": type = MessageType.Txt; return true;
            case "CLS": type = MessageType.Cls; return true;
            default: type = default; return false;
        }
    }

    public static string ToToken(this HandshakeStatus status) =>
        status == HandshakeStatus.Accept ? "ACCEPT" : "REJECT";

    public static bool TryParseStatus(string token, out HandshakeStatus status)
    {
        switch (token)
        {
            case "ACCEPT": status = HandshakeStatus.Accept; return true;
            case "REJECT": status = HandshakeStatus.Reject; return true;
            default: status = default; return false;
        }
    }
}
