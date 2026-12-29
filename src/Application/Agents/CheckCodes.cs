namespace TenantRag.Application.Agents;

/// <summary>The fixed checklist (POC 2, 03 §5). The codes are stored with every finding.</summary>
public static class CheckCodes
{
    // Calculated by RiskRules.
    public const string LtvLimit = "LTV_LIMIT";
    public const string DscrMin = "DSCR_MIN";
    public const string ValueMatch = "VALUE_MATCH";
    public const string ValueComparables = "VALUE_COMPARABLES";
    public const string ValueAge = "VALUE_AGE";
    public const string NoiMatch = "NOI_MATCH";
    public const string TenantConcentration = "TENANT_CONCENTRATION";

    // Read from the documents by an agent.
    public const string ValueIndependent = "VALUE_INDEPENDENT";
    public const string KycIdentity = "KYC_IDENTITY";
    public const string KycOwners = "KYC_OWNERS";
    public const string KycSignature = "KYC_SIGNATURE";
    public const string AmlFlag = "AML_FLAG";
}
