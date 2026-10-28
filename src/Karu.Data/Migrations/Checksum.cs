using System.Security.Cryptography;
using System.Text;

namespace Karu.Data.Migrations;

public static class Checksum
{
    /// <summary>Lower-case hex SHA-256 of the text with CRLF (and lone CR) normalised to LF, as UTF-8 without BOM.</summary>
    public static string Of(string text)
    {
        var normalised = text.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n');
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalised)));
    }

    public static string OfFile(string path) => Of(File.ReadAllText(path));
}
