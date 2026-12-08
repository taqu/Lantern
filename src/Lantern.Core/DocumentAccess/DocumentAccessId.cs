using System.Text;

namespace Lantern.Core.DocumentAccess;

/// <summary>
/// Utility methods for encoding and decoding document IDs as base64url strings
/// suitable for use in URL path segments.
/// </summary>
public static class DocumentAccessId
{
    /// <summary>
    /// Encodes a document ID (URI string) as a base64url string.
    /// </summary>
    public static string Encode(string documentId)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(documentId);
        return Base64UrlEncode(bytes);
    }

    /// <summary>
    /// Decodes a base64url string back to a document ID (URI string).
    /// </summary>
    public static string Decode(string encoded)
    {
        byte[] bytes = Base64UrlDecode(encoded);
        return Encoding.UTF8.GetString(bytes);
    }

    internal static string Base64UrlEncode(byte[] input)
    {
        return Convert.ToBase64String(input)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }

    internal static byte[] Base64UrlDecode(string input)
    {
        string s = input.Replace('-', '+').Replace('_', '/');
        int pad = s.Length % 4;
        if (pad == 2) s += "==";
        else if (pad == 3) s += "=";
        return Convert.FromBase64String(s);
    }
}
