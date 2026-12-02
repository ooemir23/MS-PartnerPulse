using System.Text.Json;
using PartnerPulse.Services;

namespace PartnerPulse.Models;

public sealed record AudienceRow(DateOnly Date, string AgeGroup, string Gender, string DeviceType, int Quantity);

/// <summary>Who acquired the app and from where. Names are localization keys or raw API values (LocalizationService returns unknown keys unchanged).</summary>
public sealed class AudienceSummary
{
    public IReadOnlyList<BreakdownItem> Sources { get; set; } = Array.Empty<BreakdownItem>();
    public IReadOnlyList<BreakdownItem> AcquisitionTypes { get; set; } = Array.Empty<BreakdownItem>();
    public IReadOnlyList<BreakdownItem> DeviceTypes { get; set; } = Array.Empty<BreakdownItem>();
    public IReadOnlyList<BreakdownItem> AgeGroups { get; set; } = Array.Empty<BreakdownItem>();
    public IReadOnlyList<BreakdownItem> Genders { get; set; } = Array.Empty<BreakdownItem>();

    public bool HasSources => Sources.Count > 0;
    public bool HasDemographics => AgeGroups.Count > 0 || Genders.Count > 0 || DeviceTypes.Count > 0;
}

public static class AudienceBuilder
{
    /// <summary>Microsoft's storeClient values grouped into web / Store app / organizations / other.</summary>
    public static string SourceKey(string storeClient)
    {
        if (storeClient.Contains("(web)", StringComparison.OrdinalIgnoreCase)) return "SourceWeb";
        if (storeClient.Contains("(client)", StringComparison.OrdinalIgnoreCase)) return "SourceStoreApp";
        if (storeClient.Contains("Volume", StringComparison.OrdinalIgnoreCase)) return "SourceVolume";
        return "SourceOther";
    }

    public static AudienceSummary Build(IEnumerable<AppAcquisitionRow> acquisitions, IEnumerable<AudienceRow> audience)
    {
        var acq = acquisitions.ToList();
        var aud = audience.ToList();
        return new AudienceSummary
        {
            Sources = Group(acq, r => SourceKey(r.StoreClient), r => r.Quantity),
            AcquisitionTypes = Group(acq, r => string.IsNullOrWhiteSpace(r.AcquisitionType) ? "UnknownLabel" : r.AcquisitionType, r => r.Quantity),
            DeviceTypes = Group(aud, r => Normalize(r.DeviceType), r => r.Quantity),
            AgeGroups = Group(aud, r => Normalize(r.AgeGroup), r => r.Quantity),
            Genders = Group(aud, r => r.Gender.ToLowerInvariant() switch { "m" => "GenderMale", "f" => "GenderFemale", _ => "UnknownLabel" }, r => r.Quantity)
        };
    }

    public static IReadOnlyList<AudienceRow> ParseRows(IEnumerable<JsonElement> elements)
    {
        static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.GetString() ?? string.Empty : string.Empty;

        var rows = new List<AudienceRow>();
        foreach (var e in elements)
        {
            if (!DateOnly.TryParse(Str(e, "date"), out var date)) continue;
            var qty = e.TryGetProperty("acquisitionQuantity", out var q) && q.TryGetDouble(out var d) ? (int)Math.Round(d) : 0;
            if (qty <= 0) continue;
            rows.Add(new AudienceRow(date, Str(e, "ageGroup"), Str(e, "gender"), Str(e, "deviceType"), qty));
        }
        return rows;
    }

    private static string Normalize(string raw) => string.IsNullOrWhiteSpace(raw) || raw.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ? "UnknownLabel" : raw;

    private static List<BreakdownItem> Group<T>(IEnumerable<T> rows, Func<T, string> key, Func<T, int> qty)
    {
        var groups = rows.GroupBy(key).Select(g => (Name: g.Key, Count: g.Sum(qty))).Where(g => g.Count > 0).OrderByDescending(g => g.Count).ToList();
        var total = groups.Sum(g => g.Count);
        return groups.Select(g => new BreakdownItem { Name = g.Name, Count = g.Count, SharePercent = total > 0 ? g.Count * 100.0 / total : 0 }).ToList();
    }
}
