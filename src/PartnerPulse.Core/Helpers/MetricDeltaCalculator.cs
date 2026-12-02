using PartnerPulse.Models;

namespace PartnerPulse.Helpers;

/// <summary>What was already counted at the last check: per-day totals and seen review ids.</summary>
public sealed class MetricBaseline
{
    public Dictionary<string, int> Acquisitions { get; set; } = new();
    public Dictionary<string, int> AddOns { get; set; } = new();
    public List<string> ReviewIds { get; set; } = new();
}

public readonly record struct MetricDelta(int NewAcquisitions, int NewAddOns, int NewReviews)
{
    public bool Any => NewAcquisitions > 0 || NewAddOns > 0 || NewReviews > 0;
}

/// <summary>
/// Detects new activity per day / per review id instead of comparing rolling-window totals,
/// which shrink when old days leave the window and then hide real new installs.
/// </summary>
public static class MetricDeltaCalculator
{
    public static MetricBaseline CreateBaseline(DashboardSnapshot s) => new()
    {
        Acquisitions = ToDaily(s.DailyAcquisitions),
        AddOns = ToDaily(s.DailyAddOnSales),
        ReviewIds = s.Reviews.Where(r => !string.IsNullOrWhiteSpace(r.Id)).Select(r => r.Id).Distinct().ToList()
    };

    public static MetricDelta Compute(MetricBaseline previous, DashboardSnapshot current)
    {
        var seen = previous.ReviewIds.ToHashSet();
        var newReviews = current.Reviews.Count(r => !string.IsNullOrWhiteSpace(r.Id) && !seen.Contains(r.Id));
        return new MetricDelta(
            Increase(previous.Acquisitions, current.DailyAcquisitions),
            Increase(previous.AddOns, current.DailyAddOnSales),
            newReviews);
    }

    // Only increases count: a day that drops (data revision) must not cancel another day's real growth.
    private static int Increase(Dictionary<string, int> before, IReadOnlyList<DailyMetricPoint> after)
        => ToDaily(after).Sum(kv => Math.Max(0, kv.Value - before.GetValueOrDefault(kv.Key)));

    private static Dictionary<string, int> ToDaily(IReadOnlyList<DailyMetricPoint> points)
        => points.GroupBy(p => p.Date.ToString("yyyy-MM-dd")).ToDictionary(g => g.Key, g => g.Sum(p => p.Count));
}
