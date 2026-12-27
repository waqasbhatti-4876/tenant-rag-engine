namespace TenantRag.Infrastructure.Keys;

public sealed class TenantKeysOptions
{
    public const string SectionName = "TenantKeys";

    /// <summary>
    /// Secret: 32 random bytes in Base64 that encrypt the tenants' own API keys. The Api and the Worker
    /// need the same one. Empty: tenants cannot save keys. Changed or lost: they must save them again.
    /// </summary>
    public string MasterKey { get; set; } = "";

    public bool IsValid()
    {
        var bytes = new byte[KeyCipher.MasterKeyBytes + 1];
        return string.IsNullOrWhiteSpace(MasterKey)
            || (
                Convert.TryFromBase64String(MasterKey, bytes, out var length)
                && length == KeyCipher.MasterKeyBytes
            );
    }
}
