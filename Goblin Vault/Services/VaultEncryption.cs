using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Goblin_Vault.Services;

internal enum VaultAccess { Unknown, Setup, Locked, Ready }

internal static class VaultEncryption
{
    // Keep each database string well below Firebase's 10 MB limit, even for
    // accounts with years of history. The entire message still has one tag.
    private const int ChunkChars = 64 * 1024;
    public static string NewCode(int bytes = 32)
    {
        var hex = Convert.ToHexString(RandomNumberGenerator.GetBytes(bytes));
        return string.Join("-", hex.Chunk(4).Select(block => new string(block)));
    }

    public static byte[] ReadCode(string code, int bytes)
    {
        var hex = string.Concat(code.Where(c => c != '-' && !char.IsWhiteSpace(c)));
        if (hex.Length != bytes * 2 || !hex.All(char.IsAsciiHexDigit)) throw new FormatException();
        return Convert.FromHexString(hex);
    }

    // The domain, format and Firebase account are authenticated on every decryption.
    public static JsonObject Seal(byte[] plaintext, byte[] key, string uid, string purpose)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(key, tag.Length);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, Context(uid, purpose));
        var encoded = Convert.ToBase64String(ciphertext);
        JsonNode payload = JsonValue.Create(encoded)!;
        if (encoded.Length > ChunkChars)
        {
            var chunks = new JsonArray();
            for (var i = 0; i < encoded.Length; i += ChunkChars)
                chunks.Add(encoded.Substring(i, Math.Min(ChunkChars, encoded.Length - i)));
            payload = chunks;
        }
        return new() { ["format"] = 2, ["nonce"] = Convert.ToBase64String(nonce),
            ["tag"] = Convert.ToBase64String(tag), ["ciphertext"] = payload };
    }

    public static byte[] Open(JsonNode envelope, byte[] key, string uid, string purpose)
    {
        if (envelope is not JsonObject obj || obj.Count != 4 || (int?)obj["format"] != 2) throw new InvalidDataException();
        var nonce = Convert.FromBase64String((string?)obj["nonce"] ?? "");
        var tag = Convert.FromBase64String((string?)obj["tag"] ?? "");
        var encoded = obj["ciphertext"] is JsonArray chunks
            ? string.Concat(chunks.Select(chunk => chunk?.GetValue<string>() ?? throw new InvalidDataException()))
            : (string?)obj["ciphertext"] ?? "";
        var ciphertext = Convert.FromBase64String(encoded);
        if (nonce.Length != 12 || tag.Length != 16 || ciphertext.Length == 0) throw new InvalidDataException();
        var result = new byte[ciphertext.Length];
        using var aes = new AesGcm(key, tag.Length);
        aes.Decrypt(nonce, ciphertext, tag, result, Context(uid, purpose));
        return result;
    }

    private static byte[] Context(string uid, string purpose) => Encoding.UTF8.GetBytes($"Goblin Vault/v2/{purpose}/{uid}");
    public static string LinkId(byte[] secret, string uid) =>
        Convert.ToHexString(HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, info: Context(uid, "link-id")));
    public static byte[] LinkKey(byte[] secret, string uid) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, info: Context(uid, "link-key"));
}
