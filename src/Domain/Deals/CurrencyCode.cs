namespace TenantRag.Domain.Deals;

internal static class CurrencyCode
{
    /// <summary>" usd " becomes "USD". Anything that is not three letters is refused.</summary>
    public static string Normalize(string currency)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currency);

        var code = currency.Trim().ToUpperInvariant();
        if (code.Length != 3 || !code.All(char.IsAsciiLetterUpper))
            throw new ArgumentException("A currency is three letters, like USD.", nameof(currency));

        return code;
    }
}
