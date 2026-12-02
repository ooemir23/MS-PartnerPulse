using System.Globalization;

namespace PartnerPulse.Helpers;

/// <summary>
/// Resolves ISO-3166 country/market codes (e.g. TR, AU, SA) into full readable names.
/// </summary>
public static class MarketNameResolver
{
    public static string FormatCountryName(string? marketCode)
    {
        if (string.IsNullOrWhiteSpace(marketCode))
        {
            return "Unknown";
        }

        var trimmed = marketCode.Trim();
        if (trimmed.Equals("Unknown", StringComparison.OrdinalIgnoreCase) || trimmed.Length != 2)
        {
            return trimmed;
        }

        var upper = trimmed.ToUpperInvariant();
        if (upper == "TR")
        {
            return "Türkiye (TR)";
        }

        try
        {
            var region = new RegionInfo(upper);
            var name = region.EnglishName;
            if (string.IsNullOrWhiteSpace(name))
            {
                name = region.DisplayName;
            }
            return $"{name} ({upper})";
        }
        catch
        {
            return upper;
        }
    }
}
