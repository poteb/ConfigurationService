using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace pote.Config.Encryption;

/// <summary>
/// The version of a stored API key: a client sends it back, so that the server sees that the key changed since the load.
/// It is a keyed hash, so a weak key cannot be guessed from it without the server's secret. The name is a part of it, so two
/// rows with an equal key have different versions.
/// </summary>
public static class ApiKeyVersion
{
    private static readonly byte[] Label = "ConfigService.ApiKeyVersion.v1"u8.ToArray();

    /// <param name="name">The stored name.</param>
    /// <param name="key">The decrypted key.</param>
    /// <param name="encryptionKey">The secret of the server (<c>JsonEncryptionKey</c>).</param>
    public static string Compute(string name, string key, string encryptionKey)
    {
        // A key of its own, derived with a fixed label: the encryption key is not used for two things.
        var hashKey = HMACSHA256.HashData(Encoding.UTF8.GetBytes(encryptionKey), Label);
        // The length of the name marks the border between the name and the key.
        var data = Encoding.UTF8.GetBytes($"{name.Length}:{name}{key}");
        return Base64Url.EncodeToString(HMACSHA256.HashData(hashKey, data));
    }
}
