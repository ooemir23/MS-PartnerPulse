using PartnerPulse.Models;

namespace PartnerPulse.Services;

/// <summary>
/// Provides realistic sample portfolio data so users can explore the cockpit before connecting Entra ID.
/// </summary>
public static class DemoDataService
{
    public static IReadOnlyList<AppPortfolioItem> GetDemoApps() => new[]
    {
        new AppPortfolioItem
        {
            ProductId = "9MSQBZTPGWX6",
            DisplayName = "PrayerBar (Demo)",
            Status = "In Microsoft Store",
            PublisherName = "OOE CO",
            LastPublishedDate = "2026-11-23"
        },
        new AppPortfolioItem
        {
            ProductId = "9DEMO2026APP",
            DisplayName = "FocusTimer Pro (Demo)",
            Status = "In Microsoft Store",
            PublisherName = "OOE CO",
            LastPublishedDate = "2026-09-14"
        }
    };

    public static DashboardSnapshot CreateSnapshot(string productId, int rangeDays)
    {
        var days = Math.Max(1, rangeDays);
        var endDate = DateOnly.FromDateTime(DateTime.Today);
        var startDate = endDate.AddDays(-days + 1);
        return CreateSnapshot(productId, startDate, endDate);
    }

    public static DashboardSnapshot CreateSnapshot(string productId, DateOnly startDate, DateOnly endDate)
    {
        if (endDate < startDate) (startDate, endDate) = (endDate, startDate);
        var days = Math.Max(1, endDate.DayNumber - startDate.DayNumber + 1);
        var isSecondary = productId.Equals("9DEMO2026APP", StringComparison.OrdinalIgnoreCase);

        var acqRows = new List<AppAcquisitionRow>();
        var inAppRows = new List<InAppAcquisitionRow>();

        var markets = isSecondary
            ? new[] { "US", "DE", "GB", "CA", "TR" }
            : new[] { "TR", "AU", "DE", "GB", "IN", "US" };

        var clients = new[] { "Microsoft Store (client)", "External web url", "Microsoft Store (web)" };
        var osVersions = new[] { "Windows 11", "Windows 11", "Windows 10" };

        for (int i = 0; i < days; i++)
        {
            var date = startDate.AddDays(i);
            int baseCount = isSecondary ? 6 + (i % 5) * 2 : 3 + (i % 4) + (i % 7 == 0 ? 4 : 0);

            acqRows.Add(new AppAcquisitionRow
            {
                Date = date,
                Market = markets[i % markets.Length],
                AcquisitionType = "Free",
                StoreClient = clients[i % clients.Length],
                OsVersion = osVersions[i % osVersions.Length],
                Quantity = baseCount
            });

            if (i % 5 == 1)
            {
                inAppRows.Add(new InAppAcquisitionRow
                {
                    Date = date,
                    AddOnId = "9NTMQDF6DLKM",
                    AddOnName = isSecondary ? "Focus Pro Annual" : "pro_annual (Pro Yıllık)",
                    AcquisitionType = "Subscription",
                    Quantity = 1,
                    RevenueUsd = 4.99m
                });
            }

            if (i % 6 == 3)
            {
                inAppRows.Add(new InAppAcquisitionRow
                {
                    Date = date,
                    AddOnId = "9P043N2ZZ5XN",
                    AddOnName = isSecondary ? "Focus Pro Lifetime" : "pro_lifetime (Pro Ömür Boyu)",
                    AcquisitionType = "Durable",
                    Quantity = 1,
                    RevenueUsd = 9.99m
                });
            }
        }

        var reviews = isSecondary
            ? new[]
            {
                new ReviewItem { Id = "r1", Date = endDate.AddDays(-1).ToString("yyyy-MM-dd"), Rating = 5, Title = "Clean timer", Text = "Sits quietly on my second monitor without distractions.", ReviewerName = "Liam K.", Market = "US", PackageVersion = "1.4.2.0" },
                new ReviewItem { Id = "r2", Date = endDate.AddDays(-4).ToString("yyyy-MM-dd"), Rating = 4, Title = "Great dark UI", Text = "Would love custom Pomodoro chimes in the next release.", ReviewerName = "Jonas M.", Market = "DE", PackageVersion = "1.4.0.0" }
            }
            : new[]
            {
                new ReviewItem { Id = "d1", Date = endDate.AddDays(-1).ToString("yyyy-MM-dd"), Rating = 5, Title = "Görev çubuğunda harika duruyor", Text = "Bilgisayarı hiç yormadan tüm vakitleri gösteriyor, ezan sesi çok net.", ReviewerName = "Ahmet Y.", Market = "TR", PackageVersion = "2.4.5.0" },
                new ReviewItem { Id = "d2", Date = endDate.AddDays(-2).ToString("yyyy-MM-dd"), Rating = 5, Title = "Best native prayer widget", Text = "Instant startup, accurate Qibla compass and clean Fluent flyout.", ReviewerName = "Omar S.", Market = "AU", PackageVersion = "2.4.5.0" },
                new ReviewItem { Id = "d3", Date = endDate.AddDays(-5).ToString("yyyy-MM-dd"), Rating = 5, Title = "Reklamsız ve sade", Text = "İmsakiye ve oyun sessiz modu tam istediğim gibi.", ReviewerName = "Zeynep K.", Market = "TR", PackageVersion = "2.4.4.0" }
            };

        var snap = PartnerCenterApiClient.BuildSnapshot(
            productId,
            isSecondary ? "FocusTimer Pro (Demo)" : "PrayerBar (Demo)",
            days,
            startDate,
            endDate,
            "Demo Mode",
            acqRows,
            inAppRows,
            reviews,
            isSecondary ? 42 : 18,
            "Demo verisi gösteriliyor. Canlı verileriniz için 'Partner Center Bağla' sekmesinden API anahtarınızı girin.",
            totalUsageMinutes: isSecondary ? 540 : 216,
            avgUsageMinutesPerDevice: isSecondary ? 12.9 : 12.0,
            usageSessions: isSecondary ? 148 : 64);

        snap.StorePageViews = snap.TotalAcquisitions * (isSecondary ? 4 : 6);
        snap.FunnelAcquisitions = snap.TotalAcquisitions;
        snap.FunnelInstalls = Math.Max(0, snap.TotalAcquisitions - 8);
        snap.FunnelUsage = isSecondary ? 42 : 18;
        return snap;
    }
}
