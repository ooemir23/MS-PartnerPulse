using System.ComponentModel;
using System.Runtime.CompilerServices;
using PartnerPulse.Helpers;

namespace PartnerPulse.Models;

public sealed class AppPortfolioItem : INotifyPropertyChanged
{
    private bool _isFavorite;

    public string ProductId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Status { get; set; } = "In Store";
    public string PublisherName { get; set; } = string.Empty;
    public string LastPublishedDate { get; set; } = string.Empty;
    public string PendingSubmissionId { get; set; } = string.Empty;

    public bool IsFavorite
    {
        get => _isFavorite;
        set
        {
            if (_isFavorite == value) return;
            _isFavorite = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FavoriteGlyph));
        }
    }

    public string FavoriteGlyph => _isFavorite ? "\uE735" : "\uE734";

    public string DisplayLabel => string.IsNullOrWhiteSpace(DisplayName)
        ? ProductId
        : $"{DisplayName} ({ProductId})";

    public override string ToString() => DisplayLabel;

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class DailyMetricPoint
{
    public DateOnly Date { get; set; }
    public string Label { get; set; } = string.Empty;
    public int Count { get; set; }
    public decimal RevenueUsd { get; set; }
}

public sealed class BreakdownItem
{
    public string Name { get; set; } = string.Empty;
    public int Count { get; set; }
    public double SharePercent { get; set; }
    public decimal RevenueUsd { get; set; }

    public string ShareFormatted => $"{SharePercent:0.0}%";
    public string RevenueFormatted => $"${RevenueUsd:0.00}";
}

public sealed class AddOnSummary
{
    public string AddOnId { get; set; } = string.Empty;
    public string AddOnName { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal RevenueUsd { get; set; }
    public string AcquisitionType { get; set; } = "Paid";

    public string DisplayName => string.IsNullOrWhiteSpace(AddOnName) ? AddOnId : AddOnName;
    public string RevenueFormatted => $"${RevenueUsd:0.00}";
}

public sealed class ReviewItem : INotifyPropertyChanged
{
    private bool _hasDeveloperResponse;
    private string _developerResponseText = string.Empty;
    private string _responseDate = string.Empty;
    private bool _isReplyBoxOpen;
    private string _draftReply = string.Empty;
    private bool _isPublicReply = true;

    public string Id { get; set; } = string.Empty;
    public string Date { get; set; } = string.Empty;
    public int Rating { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public string ReviewerName { get; set; } = string.Empty;
    public string Market { get; set; } = string.Empty;
    public string PackageVersion { get; set; } = string.Empty;
    public bool IsRevised { get; set; }

    public bool HasDeveloperResponse
    {
        get => _hasDeveloperResponse;
        set { _hasDeveloperResponse = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasReplyText)); }
    }

    public string DeveloperResponseText
    {
        get => _developerResponseText;
        set { _developerResponseText = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasReplyText)); }
    }

    public string ResponseDate
    {
        get => _responseDate;
        set { _responseDate = value; OnPropertyChanged(); }
    }

    public bool IsReplyBoxOpen
    {
        get => _isReplyBoxOpen;
        set { _isReplyBoxOpen = value; OnPropertyChanged(); }
    }

    public string DraftReply
    {
        get => _draftReply;
        set { _draftReply = value; OnPropertyChanged(); }
    }

    public bool IsPublicReply
    {
        get => _isPublicReply;
        set { _isPublicReply = value; OnPropertyChanged(); }
    }

    public bool CanReply => !string.IsNullOrWhiteSpace(Id);
    public bool HasReplyText => !string.IsNullOrWhiteSpace(_developerResponseText);

    public string StarsDisplay => new string('★', Math.Clamp(Rating, 0, 5)) + new string('☆', 5 - Math.Clamp(Rating, 0, 5));
    public string MetaSummary
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(ReviewerName)) parts.Add(ReviewerName);
            if (!string.IsNullOrWhiteSpace(Market)) parts.Add(MarketNameResolver.FormatCountryName(Market));
            if (!string.IsNullOrWhiteSpace(PackageVersion)) parts.Add($"v{PackageVersion}");
            if (!string.IsNullOrWhiteSpace(Date)) parts.Add(Date);
            return string.Join(" · ", parts);
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class StarDistributionItem
{
    public int Stars { get; set; }
    public int Count { get; set; }
    public double SharePercent { get; set; }
    public string Label => $"{Stars}★";
}

public sealed class AcquisitionDetailRow
{
    public DateOnly Date { get; set; }
    public string DateFormatted => Date == default ? "—" : Date.ToString("yyyy-MM-dd");
    public string MarketName { get; set; } = string.Empty;
    public string OsVersion { get; set; } = string.Empty;
    public string StoreClient { get; set; } = string.Empty;
    public string AcquisitionType { get; set; } = string.Empty;
    public int Quantity { get; set; }
}

public sealed class FailureHitItem
{
    public string FailureName { get; set; } = string.Empty;
    public string EventType { get; set; } = "Crash";
    public string OsVersion { get; set; } = string.Empty;
    public string PackageVersion { get; set; } = string.Empty;
    public int HitCount { get; set; }
    public int DeviceCount { get; set; }

    public string MetaSummary
    {
        get
        {
            var parts = new List<string> { EventType };
            if (!string.IsNullOrWhiteSpace(OsVersion)) parts.Add(OsVersion);
            if (!string.IsNullOrWhiteSpace(PackageVersion)) parts.Add($"v{PackageVersion}");
            return string.Join(" · ", parts);
        }
    }
}

public sealed class DashboardSnapshot
{
    public string ProductId { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public int RangeDays { get; set; } = 30;
    public string SourceLabel { get; set; } = "Demo Data";
    public DateTimeOffset FetchedAt { get; set; } = DateTimeOffset.UtcNow;

    public int TotalAcquisitions { get; set; }
    public int FreeAcquisitions { get; set; }
    public int PaidAcquisitions { get; set; }
    public int TotalAddOnQuantity { get; set; }
    public decimal TotalAddOnRevenueUsd { get; set; }
    public double AverageRating { get; set; }
    public int TotalReviews { get; set; }
    public int ActiveDevicesOptIn { get; set; }
    public double TotalUsageMinutes { get; set; }
    public double AvgUsageMinutesPerDevice { get; set; }
    public int UsageSessions { get; set; }

    public int TotalFailureHits { get; set; }
    public int CrashHits { get; set; }
    public int HangHits { get; set; }
    public int FailureAffectedDevices { get; set; }
    public int StorePageViews { get; set; }
    public int FunnelAcquisitions { get; set; }
    public int FunnelInstalls { get; set; }
    public int FunnelUsage { get; set; }
    public int FunnelConvertedCount => FunnelAcquisitions > 0 ? FunnelAcquisitions : FunnelInstalls;
    public double ConversionRatePercent => StorePageViews > 0 && FunnelConvertedCount > 0
        ? Math.Min(100.0, Math.Round(FunnelConvertedCount * 100.0 / StorePageViews, 1))
        : 0.0;
    public int PreviousPeriodAcquisitions { get; set; }
    public decimal PreviousPeriodRevenueUsd { get; set; }
    public decimal EstimatedNetRevenueUsd => Math.Round(TotalAddOnRevenueUsd * 0.85m, 2);
    public string SubmissionStatus { get; set; } = string.Empty;

    public IReadOnlyList<DailyMetricPoint> DailyAcquisitions { get; set; } = Array.Empty<DailyMetricPoint>();
    public IReadOnlyList<DailyMetricPoint> DailyAddOnSales { get; set; } = Array.Empty<DailyMetricPoint>();
    public IReadOnlyList<BreakdownItem> Markets { get; set; } = Array.Empty<BreakdownItem>();
    public IReadOnlyList<BreakdownItem> StoreClients { get; set; } = Array.Empty<BreakdownItem>();
    public IReadOnlyList<BreakdownItem> OsVersions { get; set; } = Array.Empty<BreakdownItem>();
    public IReadOnlyList<AcquisitionDetailRow> AcquisitionDetails { get; set; } = Array.Empty<AcquisitionDetailRow>();
    public IReadOnlyList<AddOnSummary> AddOns { get; set; } = Array.Empty<AddOnSummary>();
    public IReadOnlyList<ReviewItem> Reviews { get; set; } = Array.Empty<ReviewItem>();
    public IReadOnlyList<StarDistributionItem> StarDistribution { get; set; } = Array.Empty<StarDistributionItem>();
    public IReadOnlyList<FailureHitItem> Failures { get; set; } = Array.Empty<FailureHitItem>();

    public string StatusNotice { get; set; } = string.Empty;

    public AudienceSummary Audience { get; set; } = new();

    /// <summary>Compact list for overview panels; <see cref="Markets"/> holds every country.</summary>
    public IEnumerable<BreakdownItem> TopMarkets => Markets.Take(10);
}
