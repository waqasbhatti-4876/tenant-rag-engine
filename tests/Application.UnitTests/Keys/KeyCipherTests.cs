using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using TenantRag.Domain.Tenants;
using TenantRag.Infrastructure.Keys;

namespace TenantRag.Application.UnitTests.Keys;

public sealed class KeyCipherTests
{
    private const string Key = "sk-ant-a-secret-key-1234";
    private static readonly Guid Tenant = Guid.CreateVersion7();

    private readonly KeyCipher _cipher = Cipher(NewMasterKey());

    [Fact]
    public void A_key_comes_back_as_it_was_but_is_not_readable_in_between()
    {
        var stored = _cipher.Encrypt(Key, Tenant, AiProvider.Anthropic);

        Assert.DoesNotContain("secret", Encoding.UTF8.GetString(stored), StringComparison.Ordinal);
        Assert.Equal(Key, _cipher.Decrypt(stored, Tenant, AiProvider.Anthropic));
    }

    [Fact]
    public void The_same_key_looks_different_each_time() =>
        Assert.NotEqual(
            _cipher.Encrypt(Key, Tenant, AiProvider.Anthropic),
            _cipher.Encrypt(Key, Tenant, AiProvider.Anthropic)
        );

    [Fact]
    public void A_row_copied_to_another_tenant_or_provider_cannot_be_read()
    {
        var stored = _cipher.Encrypt(Key, Tenant, AiProvider.Anthropic);

        Assert.ThrowsAny<CryptographicException>(() =>
            _cipher.Decrypt(stored, Guid.CreateVersion7(), AiProvider.Anthropic)
        );
        Assert.ThrowsAny<CryptographicException>(() =>
            _cipher.Decrypt(stored, Tenant, AiProvider.OpenAi)
        );
    }

    [Fact]
    public void A_changed_row_or_another_master_key_cannot_be_read()
    {
        var stored = _cipher.Encrypt(Key, Tenant, AiProvider.Anthropic);
        Assert.ThrowsAny<CryptographicException>(() =>
            Cipher(NewMasterKey()).Decrypt(stored, Tenant, AiProvider.Anthropic)
        );
        Assert.ThrowsAny<CryptographicException>(() =>
            Cipher("").Decrypt(stored, Tenant, AiProvider.Anthropic)
        );

        stored[^1] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() =>
            _cipher.Decrypt(stored, Tenant, AiProvider.Anthropic)
        );
    }

    [Theory]
    [InlineData("", true)] // tenants cannot save keys, but the app runs
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=", true)] // 32 bytes
    [InlineData("AAAAAAAAAAAAAAAAAAAAAA==", false)] // 16 bytes
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", false)] // 33 bytes
    [InlineData("not base64!", false)]
    public void The_master_key_is_32_bytes_or_empty(string masterKey, bool valid) =>
        Assert.Equal(valid, new TenantKeysOptions { MasterKey = masterKey }.IsValid());

    private static string NewMasterKey() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(KeyCipher.MasterKeyBytes));

    private static KeyCipher Cipher(string masterKey) =>
        new(Options.Create(new TenantKeysOptions { MasterKey = masterKey }));
}
