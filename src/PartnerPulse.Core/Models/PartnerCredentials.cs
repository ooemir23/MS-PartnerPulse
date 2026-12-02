namespace PartnerPulse.Models;

/// <summary>
/// Holds Microsoft Entra ID client credentials and optional fallback Store Product IDs.
/// </summary>
public sealed class PartnerCredentials
{
    public string TenantId { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>
    /// Optional comma-separated Store IDs (e.g. 9MSQBZTPGWX6) used when Submission API app-list permissions are not assigned.
    /// </summary>
    public string ManualProductIds { get; set; } = string.Empty;

    public bool IsValid()
    {
        return !string.IsNullOrWhiteSpace(TenantId)
            && !string.IsNullOrWhiteSpace(ClientId)
            && !string.IsNullOrWhiteSpace(ClientSecret);
    }

    public IReadOnlyList<string> ParseManualProductIds()
    {
        if (string.IsNullOrWhiteSpace(ManualProductIds))
        {
            return Array.Empty<string>();
        }

        return ManualProductIds
            .Split(new[] { ',', ';', '\r', '\n', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public override string ToString()
    {
        return $"Tenant={TenantId}, Client={ClientId}, ManualIds={ManualProductIds}";
    }
}
