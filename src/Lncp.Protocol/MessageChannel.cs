using System.Net.Sockets;

namespace Lncp.Protocol;

/// <summary>
/// Thrown when bytes arriving on the TCP connection do not form a valid LNCP frame.
/// </summary>
public sealed class ProtocolException : Exception
{
    public ProtocolException(string message) : base(message) { }
}

/// <summary>
/// Wraps a TCP <see cref="NetworkStream"/> and provides framed send/receive of
/// <see cref="TcpMessage"/> values. Handles the read side of the wire format:
/// it reads the header section up to the blank line, parses Content-Length, then
/// reads exactly that many body bytes. This makes message boundaries reliable on
/// a byte-stream connection.
/// </summary>
public sealed class MessageChannel : IDisposable
{
    private readonly Stream _stream;
    private readonly List<byte> _buffer = new();
    private int _sendSeq;

    public MessageChannel(Stream stream) => _stream = stream;

    /// <summary>Sends a message, assigning it the next outbound sequence number.</summary>
    public async Task SendAsync(Func<int, TcpMessage> factory, CancellationToken ct = default)
    {
        var message = factory(++_sendSeq);
        var bytes = message.Serialize();
        await _stream.WriteAsync(bytes, ct).ConfigureAwait(false);
        await _stream.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads the next complete message from the stream. Returns null on a clean
    /// end-of-stream (peer closed the connection). Throws <see cref="ProtocolException"/>
    /// on malformed framing.
    /// </summary>
    public async Task<TcpMessage?> ReceiveAsync(CancellationToken ct = default)
    {
        // 1. Read until we have a full header section (terminated by a blank line).
        int headerEnd;
        while ((headerEnd = FindHeaderTerminator()) < 0)
        {
            if (!await FillAsync(ct).ConfigureAwait(false))
            {
                if (_buffer.Count == 0)
                    return null; // clean close on a message boundary
                throw new ProtocolException("Connection closed in the middle of a message header.");
            }
        }

        var headerBytes = _buffer.GetRange(0, headerEnd).ToArray();
        var headerText = ProtocolConstants.Encoding.GetString(headerBytes);
        var bodyStart = headerEnd + 4; // skip the CRLFCRLF terminator

        var lines = headerText.Split(ProtocolConstants.Crlf);
        var requestLine = lines.Length > 0
            ? lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries)
            : Array.Empty<string>();
        if (requestLine.Length != 2 || requestLine[0] != ProtocolConstants.ProtocolToken)
            throw new ProtocolException($"Invalid message start line: '{(lines.Length > 0 ? lines[0] : string.Empty)}'");
        if (!MessageTypeExtensions.TryParse(requestLine[1], out var type))
            throw new ProtocolException($"Unknown message type: '{requestLine[1]}'");

        var headers = HeaderParser.Parse(lines, startIndex: 1);

        var seq = headers.TryGetValue("seq", out var seqStr) && int.TryParse(seqStr, out var s) ? s : 0;

        Guid? requestId = null;
        if (headers.TryGetValue("request-id", out var idStr))
        {
            if (!Guid.TryParse(idStr, out var id))
                throw new ProtocolException($"Invalid Request-Id: '{idStr}'");
            requestId = id;
        }

        HandshakeStatus? status = null;
        if (headers.TryGetValue("status", out var statusStr))
        {
            if (!MessageTypeExtensions.TryParseStatus(statusStr, out var st))
                throw new ProtocolException($"Invalid Status: '{statusStr}'");
            status = st;
        }

        headers.TryGetValue("reason", out var reason);

        var contentLength = 0;
        if (headers.TryGetValue("content-length", out var clStr))
        {
            if (!int.TryParse(clStr, out contentLength) || contentLength < 0)
                throw new ProtocolException($"Invalid Content-Length: '{clStr}'");
        }
        if (contentLength > ProtocolConstants.MaxBodySize)
            throw new ProtocolException($"Content-Length {contentLength} exceeds maximum {ProtocolConstants.MaxBodySize}.");

        // 2. Ensure the full body is buffered.
        while (_buffer.Count < bodyStart + contentLength)
        {
            if (!await FillAsync(ct).ConfigureAwait(false))
                throw new ProtocolException("Connection closed before message body was fully received.");
        }

        var bodyBytes = _buffer.GetRange(bodyStart, contentLength).ToArray();
        var body = ProtocolConstants.Encoding.GetString(bodyBytes);

        // 3. Consume the bytes for this frame from the buffer.
        _buffer.RemoveRange(0, bodyStart + contentLength);

        return new TcpMessage
        {
            Type = type,
            Seq = seq,
            RequestId = requestId,
            Status = status,
            Reason = reason,
            Body = body
        };
    }

    /// <summary>Returns the index of the CRLFCRLF that ends the header section, or -1.</summary>
    private int FindHeaderTerminator()
    {
        for (var i = 0; i + 3 < _buffer.Count; i++)
        {
            if (_buffer[i] == (byte)'\r' && _buffer[i + 1] == (byte)'\n' &&
                _buffer[i + 2] == (byte)'\r' && _buffer[i + 3] == (byte)'\n')
                return i;
        }
        return -1;
    }

    /// <summary>Reads another chunk from the stream into the buffer. Returns false at EOF.</summary>
    private async Task<bool> FillAsync(CancellationToken ct)
    {
        var temp = new byte[4096];
        var read = await _stream.ReadAsync(temp, ct).ConfigureAwait(false);
        if (read == 0)
            return false;
        for (var i = 0; i < read; i++)
            _buffer.Add(temp[i]);
        return true;
    }

    public void Dispose() => _stream.Dispose();
}
