using System.Text;

namespace Lncp.Protocol;

/// <summary>
/// Shared constants that define the LNCP wire format. Both the Initiator and the
/// Recipient depend on these so that the two sides always agree on the protocol.
/// </summary>
public static class ProtocolConstants
{
    /// <summary>Protocol name and version that prefixes every message ("LNCP/1.0").</summary>
    public const string ProtocolName = "LNCP";
    public const string ProtocolVersion = "1.0";
    public static string ProtocolToken => $"{ProtocolName}/{ProtocolVersion}";

    /// <summary>UDP port the Recipient listens on for discovery broadcasts.</summary>
    public const int DiscoveryPort = 45678;

    /// <summary>Line terminator used throughout the protocol (CRLF, as in HTTP).</summary>
    public const string Crlf = "\r\n";

    /// <summary>All textual fields are encoded as UTF-8.</summary>
    public static readonly Encoding Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Maximum size of a single UDP discovery datagram we will accept.</summary>
    public const int MaxDatagramSize = 4096;

    /// <summary>Maximum size of a TCP message body we will accept (guards against bad framing).</summary>
    public const int MaxBodySize = 64 * 1024;
}
