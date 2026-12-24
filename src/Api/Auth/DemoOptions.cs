namespace TenantRag.Api.Auth;

/// <summary>
/// The public demo (05 §3, 09 §4): one button per tenant on the login page, signing in as that
/// tenant's demo account without a password. Section "Demo"; off unless Enabled is true.
/// </summary>
public sealed class DemoOptions
{
    public const string SectionName = "Demo";

    public bool Enabled { get; init; }

    public List<DemoAccount> Accounts { get; init; } = [];
}

public sealed class DemoAccount
{
    /// <summary>What the browser sends: "northwind".</summary>
    public string TenantSlug { get; init; } = "";

    /// <summary>The user signed in as. Never sent to the browser.</summary>
    public string Email { get; init; } = "";

    /// <summary>The button text after "Enter as": "Northwind (Real Estate)".</summary>
    public string Label { get; init; } = "";
}
