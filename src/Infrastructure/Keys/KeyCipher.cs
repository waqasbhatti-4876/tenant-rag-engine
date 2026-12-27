using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using TenantRag.Domain.Tenants;

namespace TenantRag.Infrastructure.Keys;

/// <summary>
/// Encrypts the tenants' API keys with AES-256-GCM, so a copy of the database alone gives no key away.
/// The tenant and the provider are sealed in too: a row copied to another tenant cannot be decrypted.
/// Stored as: version (1 byte), nonce (12), tag (16), ciphertext.
/// </summary>
public sealed class KeyCipher(IOptions<TenantKeysOptions> options)
{
    public const int MasterKeyBytes = 32;
    private const byte Version = 1;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;
    private const int HeaderBytes = 1 + NonceBytes + TagBytes;

    public bool HasMasterKey => !string.IsNullOrWhiteSpace(options.Value.MasterKey);

    public byte[] Encrypt(string key, Guid tenantId, AiProvider provider)
    {
        var plain = Encoding.UTF8.GetBytes(key);
        var stored = new byte[HeaderBytes + plain.Length];
        stored[0] = Version;
        var nonce = stored.AsSpan(1, NonceBytes);
        RandomNumberGenerator.Fill(nonce); // never the same twice: GCM is broken by a repeated nonce

        using var aes = CreateAes();
        aes.Encrypt(
            nonce,
            plain,
            stored.AsSpan(HeaderBytes),
            stored.AsSpan(1 + NonceBytes, TagBytes),
            Context(tenantId, provider)
        );
        return stored;
    }

    /// <exception cref="CryptographicException">Another master key, a changed row, or another tenant's row.</exception>
    public string Decrypt(byte[] stored, Guid tenantId, AiProvider provider)
    {
        if (stored.Length <= HeaderBytes || stored[0] != Version)
            throw new CryptographicException("This is not an encrypted API key.");

        var plain = new byte[stored.Length - HeaderBytes];
        using var aes = CreateAes();
        aes.Decrypt(
            stored.AsSpan(1, NonceBytes),
            stored.AsSpan(HeaderBytes),
            stored.AsSpan(1 + NonceBytes, TagBytes),
            plain,
            Context(tenantId, provider)
        );
        return Encoding.UTF8.GetString(plain);
    }

    private AesGcm CreateAes() =>
        HasMasterKey
            ? new AesGcm(Convert.FromBase64String(options.Value.MasterKey), TagBytes)
            : throw new CryptographicException("TenantKeys:MasterKey is not set.");

    private static byte[] Context(Guid tenantId, AiProvider provider) =>
        Encoding.UTF8.GetBytes($"{tenantId:N}:{provider}");
}
