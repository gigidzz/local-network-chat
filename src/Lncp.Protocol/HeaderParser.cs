namespace Lncp.Protocol;

/// <summary>
/// Helper for parsing "Key: Value" header lines. Header names are matched
/// case-insensitively (stored lower-cased); the value keeps its original casing.
/// Parsing stops at the first blank line, mirroring HTTP header semantics.
/// </summary>
internal static class HeaderParser
{
    public static Dictionary<string, string> Parse(IReadOnlyList<string> lines, int startIndex)
    {
        var headers = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = startIndex; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Length == 0)
                break; // blank line terminates the header section

            var colon = line.IndexOf(':');
            if (colon <= 0)
                continue; // skip malformed header line

            var key = line[..colon].Trim().ToLowerInvariant();
            var value = line[(colon + 1)..].Trim();
            headers[key] = value;
        }
        return headers;
    }
}
