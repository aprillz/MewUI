using System.Text;

namespace Aprillz.MewUI.Platform;

/// <summary>
/// Converts absolute local file paths to <c>file:</c> URI strings.
/// </summary>
/// <remarks>
/// Builds the string directly instead of through <see cref="Uri"/>, whose parser would otherwise be compiled into
/// every NativeAOT app that has a window.
/// </remarks>
internal static class FileUri
{
    private const string HEX = "0123456789ABCDEF";

    /// <summary>
    /// Returns the <c>file:</c> URI for an absolute drive, UNC or rooted path, or <see langword="null"/> for any other path.
    /// </summary>
    public static string? FromPath(string path)
    {
        var builder = new StringBuilder(path.Length + 16);
        string rest;
        if (path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && (path[2] == '\\' || path[2] == '/'))
        {
            builder.Append("file:///").Append(path[0]).Append(':');
            rest = path.Substring(2).Replace('\\', '/');
        }
        else if (path.Length > 2 && path[0] == '\\' && path[1] == '\\')
        {
            builder.Append("file:");
            rest = path.Replace('\\', '/');
        }
        else if (path.Length > 0 && path[0] == '/')
        {
            builder.Append("file://");
            rest = path;
        }
        else
        {
            return null;
        }

        Span<byte> encoded = stackalloc byte[4];
        for (int index = 0; index < rest.Length; index++)
        {
            char current = rest[index];
            if (IsUnescaped(current))
            {
                builder.Append(current);
                continue;
            }

            int codePointLength = char.IsHighSurrogate(current) && index + 1 < rest.Length && char.IsLowSurrogate(rest[index + 1]) ? 2 : 1;
            int byteCount = Encoding.UTF8.GetBytes(rest.AsSpan(index, codePointLength), encoded);
            for (int byteIndex = 0; byteIndex < byteCount; byteIndex++)
            {
                builder.Append('%').Append(HEX[encoded[byteIndex] >> 4]).Append(HEX[encoded[byteIndex] & 0xF]);
            }

            index += codePointLength - 1;
        }

        return builder.ToString();
    }

    // RFC 3986 unreserved characters, sub-delimiters, ':', '@' and the path separator.
    private static bool IsUnescaped(char value)
        => char.IsAsciiLetterOrDigit(value) || value is '-' or '.' or '_' or '~' or '/' or ':' or '@'
            or '!' or '$' or '&' or '\'' or '(' or ')' or '*' or '+' or ',' or ';' or '=';
}
