using System.Security.Cryptography;
using System.Text;

namespace pote.Config.Admin.Api.Auth;

/// <summary>
/// Personal Access Token values: <c>cpat_</c> + 256 random bits, base64url without padding.
/// Only the SHA-256 of the value is stored. A fast hash is enough because the value is
/// 256-bit random. Never log a value or its hash.
/// </summary>
public static class TokenFormat
{
    public const string Prefix = "cpat_";

    public static string Create() => Prefix + TokenGenerator.NewToken();

    /// <summary>SHA-256 over the UTF-8 bytes of the value.</summary>
    public static byte[] Hash(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));

    public static bool LooksLikeToken(string? value) => value != null && value.StartsWith(Prefix, StringComparison.Ordinal);
}
