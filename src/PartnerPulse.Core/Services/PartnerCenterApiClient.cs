using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PartnerPulse.Helpers;
using PartnerPulse.Models;

namespace PartnerPulse.Services;

public sealed class ConnectionTestResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;
    public IReadOnlyList<AppPortfolioItem> Apps { get; init; } = Array.Empty<AppPortfolioItem>();
}

/// <summary>
/// Official Microsoft Store Analytics & Submission REST API client (Zero Cloud: talks directly to Microsoft).
/// </summary>
public sealed class PartnerCenterApiClient
{
    private const string DevCenterBase = "https://manage.devcenter.microsoft.com";
    private const int MaxPages = 50;

    private readonly HttpClient _http;
    private readonly SemaphoreSlim _rateGate = new(1, 1);
    private DateTimeOffset _nextAllowedRequestAt = DateTimeOffset.MinValue;
    private string _cachedTokenKey = string.Empty;
    private string _cachedToken = string.Empty;
    private DateTimeOffset _cachedTokenExpiresAt = DateTimeOffset.MinValue;
    private sealed record RawAnalyticsWindow(
        DateOnly Start,
        DateOnly End,
        DateTimeOffset FetchedAt,
        string ProductName,
        IReadOnlyList<AppAcquisitionRow> AcqRows,
        IReadOnlyList<InAppAcquisitionRow> InAppRows,
        IReadOnlyList<ReviewItem> Reviews,
        IReadOnlyList<FailureHitItem> Failures,
        int ActiveDevices,
        double TotalUsageMinutes,
        double AvgUsageMinutes,
        int UsageSessions,
        int FunnelPageViews,
        int FunnelAcquisitions,
        int FunnelInstalls,
        int FunnelUsage,
        IReadOnlyList<AudienceRow> Audience,
        string Notice);

    private readonly ConcurrentDictionary<string, RawAnalyticsWindow> _rawCache = new(StringComparer.OrdinalIgnoreCase);

    public PartnerCenterApiClient(HttpClient? httpClient = null)
    {
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
    }

    public void ClearCache()
    {
        _rawCache.Clear();
        _cachedTokenKey = string.Empty;
        _cachedToken = string.Empty;
        _cachedTokenExpiresAt = DateTimeOffset.MinValue;
    }

    public async Task<string> AcquireAccessTokenAsync(PartnerCredentials creds, CancellationToken ct = default, bool forceRefresh = false)
    {
        if (!creds.IsValid())
        {
            throw new InvalidOperationException("Tenant ID, Client ID and Client Secret are required.");
        }

        var cacheKey = $"{creds.TenantId.Trim()}|{creds.ClientId.Trim()}|{creds.ClientSecret.GetHashCode()}";
        if (!forceRefresh && _cachedTokenKey == cacheKey && !string.IsNullOrEmpty(_cachedToken) && DateTimeOffset.UtcNow < _cachedTokenExpiresAt)
        {
            return _cachedToken;
        }

        var tokenUrl = $"https://login.microsoftonline.com/{Uri.EscapeDataString(creds.TenantId.Trim())}/oauth2/token";
        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = creds.ClientId.Trim(),
            ["client_secret"] = creds.ClientSecret,
            ["resource"] = DevCenterBase
        });

        using var response = await _http.PostAsync(tokenUrl, body, ct);
        var raw = await response.Content.ReadAsStringAsync(ct);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Entra ID token error ({(int)response.StatusCode}): {ExtractErrorDescription(raw)}");
        }

        using var doc = JsonDocument.Parse(raw);
        if (TryGetString(doc.RootElement, "access_token", out var token) && !string.IsNullOrWhiteSpace(token))
        {
            int expiresIn = GetInt(doc.RootElement, "expires_in");
            if (expiresIn <= 120) expiresIn = 3500;
            _cachedTokenKey = cacheKey;
            _cachedToken = token;
            _cachedTokenExpiresAt = DateTimeOffset.UtcNow.AddSeconds(expiresIn - 120);
            return token;
        }

        throw new InvalidOperationException("Entra ID response did not contain an access_token.");
    }

    public async Task<ConnectionTestResult> TestConnectionAsync(PartnerCredentials creds, CancellationToken ct = default, bool forceTokenRefresh = false)
    {
        try
        {
            var token = await AcquireAccessTokenAsync(creds, ct, forceRefresh: forceTokenRefresh);
            var apps = new List<AppPortfolioItem>();
            string? listWarning = null;

            try
            {
                apps.AddRange(await GetApplicationsAsync(token, ct));
            }
            catch (Exception ex)
            {
                listWarning = ex.Message;
            }

            foreach (var manualId in creds.ParseManualProductIds())
            {
                if (!apps.Any(a => a.ProductId.Equals(manualId, StringComparison.OrdinalIgnoreCase)))
                {
                    apps.Add(new AppPortfolioItem
                    {
                        ProductId = manualId,
                        DisplayName = manualId,
                        Status = "Configured ID"
                    });
                }
            }

            var message = apps.Count > 0
                ? $"Connected successfully. Found {apps.Count} app(s)."
                : listWarning is null
                    ? "Token verified, no apps returned. Enter Store Product ID(s) below if needed."
                    : $"Token verified (app list requires Submission role; add Store Product ID manually). Details: {listWarning}";

            return new ConnectionTestResult
            {
                Success = true,
                Message = message,
                Apps = apps
            };
        }
        catch (Exception ex)
        {
            return new ConnectionTestResult
            {
                Success = false,
                Message = ex.Message
            };
        }
    }

    /// <summary>Store release state: pending submission if any, else the live one. Needs the Submission API (Manager role).</summary>
    public async Task<ReleaseStatus> GetReleaseStatusAsync(PartnerCredentials creds, string productId, CancellationToken ct = default)
    {
        var token = await AcquireAccessTokenAsync(creds, ct);
        var id = Uri.EscapeDataString(productId);
        var app = $"{DevCenterBase}/v1.0/my/applications/{id}";

        var (pendingId, publishedId) = ReleaseStatusParser.ParseApplication(await GetStringAsync(app, token, ct));
        var result = new ReleaseStatus { ProductId = productId, Status = "Published" };

        if (publishedId != null)
        {
            result.LiveVersion = ReleaseStatusParser.ParseVersion(await GetStringAsync($"{app}/submissions/{publishedId}", token, ct));
        }

        if (pendingId != null)
        {
            result.HasPending = true;
            var (status, errors) = ReleaseStatusParser.ParseStatus(await GetStringAsync($"{app}/submissions/{pendingId}/status", token, ct));
            result.Status = status;
            result.Errors = errors;
            result.PendingVersion = ReleaseStatusParser.ParseVersion(await GetStringAsync($"{app}/submissions/{pendingId}", token, ct));
        }
        return result;
    }

    public async Task<IReadOnlyList<AppPortfolioItem>> GetApplicationsAsync(string accessToken, CancellationToken ct = default)
    {
        var raw = await GetStringAsync($"{DevCenterBase}/v1.0/my/applications", accessToken, ct);
        return ParseApplicationsJson(raw);
    }

    public async Task<DashboardSnapshot> FetchDashboardAsync(
        PartnerCredentials creds,
        string productId,
        string productName,
        int rangeDays,
        CancellationToken ct = default)
    {
        var endDate = DateOnly.FromDateTime(DateTime.UtcNow.Date);
        var startDate = endDate.AddDays(-Math.Max(1, rangeDays) + 1);
        return await FetchDashboardAsync(creds, productId, productName, startDate, endDate, ct);
    }

    public async Task<DashboardSnapshot> FetchDashboardAsync(
        PartnerCredentials creds,
        string productId,
        string productName,
        DateOnly startDate,
        DateOnly endDate,
        CancellationToken ct = default,
        bool forceRefresh = false)
    {
        if (endDate < startDate)
        {
            (startDate, endDate) = (endDate, startDate);
        }

        if (!forceRefresh
            && _rawCache.TryGetValue(productId, out var raw)
            && DateTimeOffset.UtcNow - raw.FetchedAt < TimeSpan.FromMinutes(5)
            && raw.Start <= startDate
            && raw.End >= endDate)
        {
            return SliceSnapshot(raw, productId, productName, startDate, endDate);
        }

        // Fetch at least a 90-day window so Günlük / Haftalık / Aylık / 90G switches are instant with zero extra API calls.
        var min90Start = endDate.AddDays(-89);
        var fetchStart = startDate < min90Start ? startDate : min90Start;

        var token = await AcquireAccessTokenAsync(creds, ct);
        var startStr = fetchStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var endStr = endDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var encodedId = Uri.EscapeDataString(productId);

        var acqUrl = $"{DevCenterBase}/v1.0/my/analytics/appacquisitions?applicationId={encodedId}&startDate={startStr}&endDate={endStr}&groupby=date,market,acquisitionType,storeClient,osVersion&top=10000";
        var inAppUrl = $"{DevCenterBase}/v1.0/my/analytics/inappacquisitions?applicationId={encodedId}&startDate={startStr}&endDate={endStr}&top=10000";
        var reviewsUrl = $"{DevCenterBase}/v1.0/my/analytics/reviews?applicationId={encodedId}&startDate={startStr}&endDate={endStr}&top=100";
        var usageUrl = $"{DevCenterBase}/v1.0/my/analytics/usagemonthly?applicationId={encodedId}&startDate={startStr}&endDate={endStr}&top=100";
        var failureUrl = $"{DevCenterBase}/v1.0/my/analytics/failurehits?applicationId={encodedId}&startDate={startStr}&endDate={endStr}&top=100";
        var funnelUrl = $"{DevCenterBase}/v1.0/my/analytics/funnel?applicationId={encodedId}&startDate={startStr}&endDate={endStr}";
        var audienceUrl = $"{DevCenterBase}/v1.0/my/analytics/appacquisitions?applicationId={encodedId}&startDate={startStr}&endDate={endStr}&groupby=date,ageGroup,gender,deviceType&top=10000";

        // All six endpoints are independent: start them together. GetStringAsync still spaces request starts to avoid 429 bursts.
        // Optional endpoints never fail the dashboard, but a failure must be visible (not shown as a silent 0).
        var failedEndpoints = new ConcurrentBag<string>();
        async Task<T?> Optional<T>(string name, Func<Task<T>> call) where T : class
        {
            try { return await call(); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { failedEndpoints.Add($"{name}: {ex.Message}"); return null; }
        }

        var acqTask = GetPagedRowsAsync(acqUrl, token, ct);
        var inAppTask = Optional("Add-ons", () => GetPagedRowsInAppAsync(inAppUrl, token, ct));
        var reviewsTask = Optional("Reviews", () => GetPagedReviewsAsync(reviewsUrl, token, ct));
        var usageTask = Optional("Usage", () => GetStringAsync(usageUrl, token, ct));
        var failureTask = Optional("Failures", () => GetStringAsync(failureUrl, token, ct));
        var funnelTask = Optional("Funnel", () => GetStringAsync(funnelUrl, token, ct));
        var audienceTask = Optional("Audience", () => GetPagedElementsAsync(audienceUrl, token, ct));

        var acqRows = await acqTask;

        var inAppRows = await inAppTask ?? Array.Empty<InAppAcquisitionRow>();
        var reviews = await reviewsTask ?? Array.Empty<ReviewItem>();

        int activeDevices = 0;
        double totalUsageMinutes = 0;
        double avgUsageMinutes = 0;
        int usageSessions = 0;
        var usageJson = await usageTask;
        if (usageJson != null) (activeDevices, totalUsageMinutes, avgUsageMinutes, usageSessions) = ParseUsageMetricsJson(usageJson);

        var failJson = await failureTask;
        IReadOnlyList<FailureHitItem> failures = failJson == null ? Array.Empty<FailureHitItem>() : ParseFailureHitsJson(failJson);

        int funnelViews = 0, funnelAcq = 0, funnelInstalls = 0, funnelUsage = 0;
        var funnelJson = await funnelTask;
        if (funnelJson != null) (funnelViews, funnelAcq, funnelInstalls, funnelUsage) = ParseFunnelMetricsJson(funnelJson);

        var audienceElements = await audienceTask;
        var audience = audienceElements == null ? Array.Empty<AudienceRow>() : AudienceBuilder.ParseRows(audienceElements);

        var notices = failedEndpoints.Select(f => "Data unavailable (" + f + ")").Order().ToList();

        var window = new RawAnalyticsWindow(
            fetchStart,
            endDate,
            DateTimeOffset.UtcNow,
            productName,
            acqRows,
            inAppRows,
            reviews,
            failures,
            activeDevices,
            totalUsageMinutes,
            avgUsageMinutes,
            usageSessions,
            funnelViews,
            funnelAcq,
            funnelInstalls,
            funnelUsage,
            audience,
            string.Join(" ", notices));

        _rawCache[productId] = window;
        return SliceSnapshot(window, productId, productName, startDate, endDate);
    }

    private static DashboardSnapshot SliceSnapshot(
        RawAnalyticsWindow raw,
        string productId,
        string productName,
        DateOnly startDate,
        DateOnly endDate)
    {
        int rangeDays = Math.Max(1, endDate.DayNumber - startDate.DayNumber + 1);
        var filteredAcq = raw.AcqRows.Where(r => r.Date >= startDate && r.Date <= endDate).ToList();
        var filteredInApp = raw.InAppRows.Where(r => r.Date >= startDate && r.Date <= endDate).ToList();
        var filteredReviews = raw.Reviews.Where(r =>
        {
            var d = ParseDateOnly(r.Date);
            return d == default || (d >= startDate && d <= endDate);
        }).ToList();

        var prevEnd = startDate.AddDays(-1);
        var prevStart = prevEnd.AddDays(-(rangeDays - 1));
        int prevAcq = raw.AcqRows.Where(r => r.Date >= prevStart && r.Date <= prevEnd).Sum(r => r.Quantity);
        decimal prevRev = raw.InAppRows.Where(r => r.Date >= prevStart && r.Date <= prevEnd).Sum(r => r.RevenueUsd);

        var snap = BuildSnapshot(
            productId,
            productName,
            rangeDays,
            startDate,
            endDate,
            "Live Partner Center",
            filteredAcq,
            filteredInApp,
            filteredReviews,
            raw.ActiveDevices,
            raw.Notice,
            raw.TotalUsageMinutes,
            raw.AvgUsageMinutes,
            raw.UsageSessions);

        snap.Failures = raw.Failures;
        snap.TotalFailureHits = raw.Failures.Sum(f => f.HitCount);
        snap.CrashHits = raw.Failures.Where(f => f.EventType.Contains("Crash", StringComparison.OrdinalIgnoreCase)).Sum(f => f.HitCount);
        snap.HangHits = raw.Failures.Where(f => f.EventType.Contains("Hang", StringComparison.OrdinalIgnoreCase)).Sum(f => f.HitCount);
        snap.FailureAffectedDevices = raw.Failures.Sum(f => f.DeviceCount);
        snap.Audience = AudienceBuilder.Build(filteredAcq, raw.Audience.Where(a => a.Date >= startDate && a.Date <= endDate));
        snap.StorePageViews = raw.FunnelPageViews;
        snap.FunnelAcquisitions = raw.FunnelAcquisitions;
        snap.FunnelInstalls = raw.FunnelInstalls;
        snap.FunnelUsage = raw.FunnelUsage;
        snap.PreviousPeriodAcquisitions = prevAcq;
        snap.PreviousPeriodRevenueUsd = prevRev;
        return snap;
    }

    public async Task SubmitReviewResponseAsync(
        PartnerCredentials creds,
        string applicationId,
        string reviewId,
        string responseText,
        string supportEmail,
        bool isPublic = true,
        CancellationToken ct = default)
    {
        var token = await AcquireAccessTokenAsync(creds, ct);
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteStartArray("Responses");
            w.WriteStartObject();
            w.WriteString("ApplicationId", applicationId.Trim());
            w.WriteString("ReviewId", reviewId.Trim());
            w.WriteString("ResponseText", responseText.Trim());
            w.WriteString("SupportEmail", supportEmail.Trim());
            w.WriteBoolean("IsPublic", isPublic);
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();
        }

        var json = Encoding.UTF8.GetString(ms.ToArray());
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{DevCenterBase}/v1.0/my/reviews/responses");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Content = new StringContent(json, Encoding.UTF8, "application/json");

        using var resp = await _http.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Review reply failed ({(int)resp.StatusCode}): {ExtractErrorDescription(body)}");
        }
    }

    public static IReadOnlyList<AppPortfolioItem> ParseApplicationsJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<AppPortfolioItem>();
        if (!TryGetArray(doc.RootElement, "value", out var arr))
        {
            return list;
        }

        foreach (var el in arr.EnumerateArray())
        {
            var id = GetString(el, "id");
            if (string.IsNullOrWhiteSpace(id)) continue;

            var name = GetString(el, "primaryName");
            if (string.IsNullOrWhiteSpace(name)) name = id;

            var hasPending = el.TryGetProperty("pendingApplicationSubmission", out var pending) && pending.ValueKind == JsonValueKind.Object;
            var hasPublished = el.TryGetProperty("lastPublishedApplicationSubmission", out var pub) && pub.ValueKind == JsonValueKind.Object;
            var pendingId = hasPending ? GetString(pending, "id") : string.Empty;
            var status = hasPublished && hasPending ? "In Store (Update Pending)"
                : hasPublished ? "In Microsoft Store"
                : hasPending ? "Draft / In Submission"
                : "Registered";

            list.Add(new AppPortfolioItem
            {
                ProductId = id,
                DisplayName = name,
                Status = status,
                PublisherName = GetString(el, "publisherName"),
                LastPublishedDate = GetString(el, "firstPublishedDate"),
                PendingSubmissionId = pendingId
            });
        }

        return list;
    }

    public static IReadOnlyList<AppAcquisitionRow> ParseAppAcquisitionsJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<AppAcquisitionRow>();
        if (!TryGetArray(doc.RootElement, "Value", out var arr))
        {
            return list;
        }

        foreach (var el in arr.EnumerateArray())
        {
            list.Add(new AppAcquisitionRow
            {
                Date = ParseDateOnly(GetString(el, "date")),
                Market = FallbackIfEmpty(GetString(el, "market"), "Unknown"),
                AcquisitionType = FallbackIfEmpty(GetString(el, "acquisitionType"), "Free"),
                StoreClient = FallbackIfEmpty(GetString(el, "storeClient"), "Microsoft Store"),
                OsVersion = FallbackIfEmpty(GetString(el, "osVersion"), "Unknown"),
                Quantity = GetInt(el, "acquisitionQuantity", "orderQuantity", "quantity")
            });
        }

        return list;
    }

    public static IReadOnlyList<InAppAcquisitionRow> ParseInAppAcquisitionsJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<InAppAcquisitionRow>();
        if (!TryGetArray(doc.RootElement, "Value", out var arr))
        {
            return list;
        }

        foreach (var el in arr.EnumerateArray())
        {
            list.Add(new InAppAcquisitionRow
            {
                Date = ParseDateOnly(GetString(el, "date")),
                AddOnId = GetString(el, "inAppProductId"),
                AddOnName = FallbackIfEmpty(GetString(el, "inAppProductName"), GetString(el, "inAppProductId")),
                AcquisitionType = FallbackIfEmpty(GetString(el, "acquisitionType"), "Paid"),
                Quantity = GetInt(el, "orderQuantity", "acquisitionQuantity", "quantity"),
                RevenueUsd = GetDecimal(el, "purchasePriceUSDAmount", "priceUSDAmount", "revenueUSD", "revenue")
            });
        }

        return list;
    }

    public static IReadOnlyList<ReviewItem> ParseReviewsJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<ReviewItem>();
        if (!TryGetArray(doc.RootElement, "Value", out var arr))
        {
            return list;
        }

        foreach (var el in arr.EnumerateArray())
        {
            var respText = GetString(el, "responseText");
            list.Add(new ReviewItem
            {
                Id = GetString(el, "id"),
                Date = FormatShortDate(GetString(el, "date")),
                Rating = Math.Clamp(GetInt(el, "rating"), 1, 5),
                Title = GetString(el, "reviewTitle"),
                Text = GetString(el, "reviewText"),
                ReviewerName = FallbackIfEmpty(GetString(el, "reviewerName"), "Microsoft Store User"),
                Market = GetString(el, "market"),
                PackageVersion = GetString(el, "packageVersion"),
                IsRevised = GetBool(el, "isRevised"),
                HasDeveloperResponse = !string.IsNullOrWhiteSpace(respText),
                DeveloperResponseText = respText,
                ResponseDate = FormatShortDate(GetString(el, "responseDate"))
            });
        }

        return list;
    }

    public static (int PageViews, int Acquisitions, int Installs, int Usage) ParseFunnelMetricsJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!TryGetArray(doc.RootElement, "Value", out var arr))
        {
            return (0, 0, 0, 0);
        }

        int views = 0, acq = 0, installs = 0, usage = 0;
        foreach (var el in arr.EnumerateArray())
        {
            var type = GetString(el, "MetricType");
            if (string.IsNullOrWhiteSpace(type)) type = GetString(el, "metricType");
            int count = GetInt(el, "UserCount", "userCount", "Count", "count");

            if (type.Equals("PageView", StringComparison.OrdinalIgnoreCase)) views += count;
            else if (type.Equals("Acquisition", StringComparison.OrdinalIgnoreCase)) acq += count;
            else if (type.Equals("Install", StringComparison.OrdinalIgnoreCase)) installs += count;
            else if (type.Equals("Usage", StringComparison.OrdinalIgnoreCase)) usage += count;
        }

        return (views, acq, installs, usage);
    }

    public static IReadOnlyList<FailureHitItem> ParseFailureHitsJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<FailureHitItem>();
        if (!TryGetArray(doc.RootElement, "Value", out var arr))
        {
            return list;
        }

        foreach (var el in arr.EnumerateArray())
        {
            list.Add(new FailureHitItem
            {
                FailureName = FallbackIfEmpty(FallbackIfEmpty(GetString(el, "failureName"), GetString(el, "failureHash")), "Unknown Failure"),
                EventType = FallbackIfEmpty(GetString(el, "eventType"), "Crash"),
                OsVersion = GetString(el, "osVersion"),
                PackageVersion = GetString(el, "packageVersion"),
                HitCount = GetInt(el, "hitCount", "failureCount", "count"),
                DeviceCount = GetInt(el, "deviceCount", "affectedDevices")
            });
        }

        return list.OrderByDescending(f => f.HitCount).Take(25).ToList();
    }

    public static int ParseUsageActiveDevicesJson(string json)
        => ParseUsageMetricsJson(json).ActiveDevices;

    public static (int ActiveDevices, double TotalUsageMinutes, double AvgUsageMinutes, int Sessions) ParseUsageMetricsJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!TryGetArray(doc.RootElement, "Value", out var arr))
        {
            return (0, 0, 0, 0);
        }

        int maxActive = 0;
        double totalMinutes = 0;
        double maxAvgMinutes = 0;
        int totalSessions = 0;

        foreach (var el in arr.EnumerateArray())
        {
            var count = GetInt(el, "monthlyActiveDevices", "activeDevices", "deviceCount");
            if (count > maxActive) maxActive = count;

            var mins = (double)GetDecimal(el, "engagementDurationMinutes", "usageDurationInMinutes", "totalUsageDurationInMinutes", "usageDuration");
            if (mins > 0) totalMinutes += mins;

            var avgMins = (double)GetDecimal(el, "averageUsageDurationMinutes", "avgEngagementDurationMinutes");
            if (avgMins > maxAvgMinutes) maxAvgMinutes = avgMins;

            var sess = GetInt(el, "usageCount", "sessionCount", "totalSessions");
            if (sess > 0) totalSessions += sess;
        }

        double computedAvg = maxAvgMinutes > 0
            ? maxAvgMinutes
            : (maxActive > 0 && totalMinutes > 0 ? Math.Round(totalMinutes / maxActive, 1) : 0);

        return (maxActive, Math.Round(totalMinutes, 1), computedAvg, totalSessions);
    }

    public static DashboardSnapshot BuildSnapshot(
        string productId,
        string productName,
        int rangeDays,
        DateOnly startDate,
        DateOnly endDate,
        string sourceLabel,
        IReadOnlyList<AppAcquisitionRow> acqRows,
        IReadOnlyList<InAppAcquisitionRow> inAppRows,
        IReadOnlyList<ReviewItem> reviews,
        int activeDevicesOptIn,
        string statusNotice = "",
        double totalUsageMinutes = 0,
        double avgUsageMinutesPerDevice = 0,
        int usageSessions = 0)
    {
        var totalAcq = acqRows.Sum(r => r.Quantity);
        var freeAcq = acqRows.Where(r => r.AcquisitionType.Equals("Free", StringComparison.OrdinalIgnoreCase)).Sum(r => r.Quantity);
        var paidAcq = Math.Max(0, totalAcq - freeAcq);

        var dailyAcqMap = acqRows
            .Where(r => r.Date != default)
            .GroupBy(r => r.Date)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Quantity));

        var dailyInAppMap = inAppRows
            .Where(r => r.Date != default)
            .GroupBy(r => r.Date)
            .ToDictionary(g => g.Key, g => (Count: g.Sum(x => x.Quantity), Revenue: g.Sum(x => x.RevenueUsd)));

        var dailyAcqSeries = new List<DailyMetricPoint>();
        var dailyAddOnSeries = new List<DailyMetricPoint>();

        for (var d = startDate; d <= endDate; d = d.AddDays(1))
        {
            var label = d.ToString("dd MMM", CultureInfo.InvariantCulture);
            dailyAcqMap.TryGetValue(d, out var acqCount);
            dailyAcqSeries.Add(new DailyMetricPoint { Date = d, Label = label, Count = acqCount });

            dailyInAppMap.TryGetValue(d, out var inAppStats);
            dailyAddOnSeries.Add(new DailyMetricPoint { Date = d, Label = label, Count = inAppStats.Count, RevenueUsd = inAppStats.Revenue });
        }

        var markets = acqRows
            .GroupBy(r => r.Market)
            .Select(g => new BreakdownItem
            {
                Name = MarketNameResolver.FormatCountryName(g.Key),
                Count = g.Sum(x => x.Quantity),
                SharePercent = totalAcq > 0 ? g.Sum(x => x.Quantity) * 100.0 / totalAcq : 0
            })
            .OrderByDescending(m => m.Count)
            .ToList(); // all markets: a country must never silently disappear from the list

        var clients = acqRows
            .GroupBy(r => r.StoreClient)
            .Select(g => new BreakdownItem
            {
                Name = g.Key,
                Count = g.Sum(x => x.Quantity),
                SharePercent = totalAcq > 0 ? g.Sum(x => x.Quantity) * 100.0 / totalAcq : 0
            })
            .OrderByDescending(c => c.Count)
            .Take(6)
            .ToList();

        var osVersions = acqRows
            .GroupBy(r => string.IsNullOrWhiteSpace(r.OsVersion) ? "Unknown" : r.OsVersion)
            .Select(g => new BreakdownItem
            {
                Name = g.Key,
                Count = g.Sum(x => x.Quantity),
                SharePercent = totalAcq > 0 ? g.Sum(x => x.Quantity) * 100.0 / totalAcq : 0
            })
            .OrderByDescending(o => o.Count)
            .Take(6)
            .ToList();

        var acqDetails = acqRows
            .Where(r => r.Quantity > 0)
            .GroupBy(r => (r.Date, Market: MarketNameResolver.FormatCountryName(r.Market), Os: string.IsNullOrWhiteSpace(r.OsVersion) ? "Unknown" : r.OsVersion, r.StoreClient, r.AcquisitionType))
            .Select(g => new AcquisitionDetailRow
            {
                Date = g.Key.Date,
                MarketName = g.Key.Market,
                OsVersion = g.Key.Os,
                StoreClient = g.Key.StoreClient,
                AcquisitionType = g.Key.AcquisitionType,
                Quantity = g.Sum(x => x.Quantity)
            })
            .OrderByDescending(x => x.Date)
            .ThenByDescending(x => x.Quantity)
            .Take(100)
            .ToList();

        var addOns = inAppRows
            .GroupBy(r => string.IsNullOrWhiteSpace(r.AddOnId) ? r.AddOnName : r.AddOnId, StringComparer.OrdinalIgnoreCase)
            .Select(g => new AddOnSummary
            {
                AddOnId = g.First().AddOnId,
                AddOnName = g.First().AddOnName,
                AcquisitionType = g.First().AcquisitionType,
                Quantity = g.Sum(x => x.Quantity),
                RevenueUsd = g.Sum(x => x.RevenueUsd)
            })
            .OrderByDescending(a => a.RevenueUsd)
            .ThenByDescending(a => a.Quantity)
            .ToList();

        var totalReviews = reviews.Count;
        var avgRating = totalReviews > 0 ? Math.Round(reviews.Average(r => r.Rating), 2) : 0.0;
        var stars = Enumerable.Range(1, 5)
            .Reverse()
            .Select(s =>
            {
                var c = reviews.Count(r => r.Rating == s);
                return new StarDistributionItem
                {
                    Stars = s,
                    Count = c,
                    SharePercent = totalReviews > 0 ? c * 100.0 / totalReviews : 0
                };
            })
            .ToList();

        return new DashboardSnapshot
        {
            ProductId = productId,
            ProductName = productName,
            RangeDays = rangeDays,
            SourceLabel = sourceLabel,
            FetchedAt = DateTimeOffset.Now,
            TotalAcquisitions = totalAcq,
            FreeAcquisitions = freeAcq,
            PaidAcquisitions = paidAcq,
            TotalAddOnQuantity = inAppRows.Sum(r => r.Quantity),
            TotalAddOnRevenueUsd = inAppRows.Sum(r => r.RevenueUsd),
            AverageRating = avgRating,
            TotalReviews = totalReviews,
            ActiveDevicesOptIn = activeDevicesOptIn,
            TotalUsageMinutes = totalUsageMinutes,
            AvgUsageMinutesPerDevice = avgUsageMinutesPerDevice,
            UsageSessions = usageSessions,
            DailyAcquisitions = dailyAcqSeries,
            DailyAddOnSales = dailyAddOnSeries,
            Markets = markets,
            StoreClients = clients,
            OsVersions = osVersions,
            AcquisitionDetails = acqDetails,
            AddOns = addOns,
            Reviews = reviews.OrderByDescending(r => r.Date).ToList(),
            StarDistribution = stars,
            StatusNotice = statusNotice
        };
    }

    private async Task<IReadOnlyList<JsonElement>> GetPagedElementsAsync(string initialUrl, string accessToken, CancellationToken ct)
    {
        var items = new List<JsonElement>();
        string? nextUrl = initialUrl;

        for (int page = 0; page < MaxPages && !string.IsNullOrWhiteSpace(nextUrl); page++)
        {
            var raw = await GetStringAsync(nextUrl, accessToken, ct);
            using var doc = JsonDocument.Parse(raw);
            if (TryGetArray(doc.RootElement, "Value", out var arr))
            {
                foreach (var el in arr.EnumerateArray())
                {
                    items.Add(el.Clone());
                }
            }

            nextUrl = TryGetString(doc.RootElement, "@nextLink", out var link) && !string.IsNullOrWhiteSpace(link)
                ? (link.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? link : DevCenterBase + link)
                : null;
        }

        return items;
    }

    private async Task<IReadOnlyList<T>> GetPagedParsedAsync<T>(string url, string token, Func<string, IReadOnlyList<T>> parser, CancellationToken ct)
    {
        var result = new List<T>();
        var elements = await GetPagedElementsAsync(url, token, ct);
        if (elements.Count == 0) return result;

        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WritePropertyName("Value");
            w.WriteStartArray();
            foreach (var el in elements)
            {
                el.WriteTo(w);
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }

        return parser(Encoding.UTF8.GetString(ms.ToArray()));
    }

    private async Task<IReadOnlyList<AppAcquisitionRow>> GetPagedRowsAsync(string url, string token, CancellationToken ct)
        => await GetPagedParsedAsync(url, token, ParseAppAcquisitionsJson, ct);

    private async Task<IReadOnlyList<InAppAcquisitionRow>> GetPagedRowsInAppAsync(string url, string token, CancellationToken ct)
        => await GetPagedParsedAsync(url, token, ParseInAppAcquisitionsJson, ct);

    private async Task<IReadOnlyList<ReviewItem>> GetPagedReviewsAsync(string url, string token, CancellationToken ct)
        => await GetPagedParsedAsync(url, token, ParseReviewsJson, ct);

    // Note: keep overload separation clean inside FetchDashboardAsync
    private Task<IReadOnlyList<AppAcquisitionRow>> FetchAppAcqAsync(string url, string token, CancellationToken ct)
        => GetPagedRowsAsync(url, token, ct);

    private async Task<string> GetStringAsync(string url, string accessToken, CancellationToken ct)
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            string body;
            int statusCode;
            TimeSpan? retryAfterHeader;

            // Reserve a start slot under the gate, then send outside it so requests overlap (spacing, not serialization).
            TimeSpan wait;
            await _rateGate.WaitAsync(ct);
            try
            {
                var slot = _nextAllowedRequestAt > DateTimeOffset.UtcNow ? _nextAllowedRequestAt : DateTimeOffset.UtcNow;
                _nextAllowedRequestAt = slot.AddMilliseconds(150);
                wait = slot - DateTimeOffset.UtcNow;
            }
            finally
            {
                _rateGate.Release();
            }

            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);

            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

                using var resp = await _http.SendAsync(req, ct);
                body = await resp.Content.ReadAsStringAsync(ct);
                statusCode = (int)resp.StatusCode;
                retryAfterHeader = resp.Headers.RetryAfter?.Delta;
                if (resp.IsSuccessStatusCode) return body;
            }

            if (statusCode == 429 && attempt < 3)
            {
                var delay = ParseRetryDelay(retryAfterHeader, body);
                _nextAllowedRequestAt = DateTimeOffset.UtcNow + delay;
                await Task.Delay(delay, ct);
                continue;
            }

            throw new InvalidOperationException($"Partner Center API {statusCode}: {ExtractErrorDescription(body)}");
        }

        throw new InvalidOperationException("Partner Center API 429: Rate limit exceeded after retries.");
    }

    private static TimeSpan ParseRetryDelay(TimeSpan? headerDelta, string body)
    {
        if (headerDelta.HasValue && headerDelta.Value > TimeSpan.Zero)
        {
            var clamped = headerDelta.Value + TimeSpan.FromMilliseconds(400);
            return clamped > TimeSpan.FromSeconds(8) ? TimeSpan.FromSeconds(8) : clamped;
        }

        var match = Regex.Match(body ?? string.Empty, @"try again in\s+(\d+)\s+second", RegexOptions.IgnoreCase);
        if (match.Success && int.TryParse(match.Groups[1].Value, out int secs))
        {
            var clamped = Math.Clamp(secs, 1, 7);
            return TimeSpan.FromSeconds(clamped + 0.5);
        }

        return TimeSpan.FromSeconds(3.5);
    }

    private static string ExtractErrorDescription(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return "Empty error response";
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (TryGetString(doc.RootElement, "error_description", out var desc)) return desc;
            if (TryGetString(doc.RootElement, "message", out var msg)) return msg;
            if (doc.RootElement.TryGetProperty("error", out var errObj) && errObj.ValueKind == JsonValueKind.Object && TryGetString(errObj, "message", out var nestedMsg))
            {
                return nestedMsg;
            }
        }
        catch
        {
            // Return truncated raw text below.
        }
        return body.Length > 240 ? body[..240] : body;
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.ValueKind == JsonValueKind.Object)
        {
            if (obj.TryGetProperty(name, out value)) return true;
            foreach (var prop in obj.EnumerateObject())
            {
                if (prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    value = prop.Value;
                    return true;
                }
            }
        }
        value = default;
        return false;
    }

    private static bool TryGetArray(JsonElement obj, string name, out JsonElement arr)
    {
        if (TryGetPropertyIgnoreCase(obj, name, out arr) && arr.ValueKind == JsonValueKind.Array)
        {
            return true;
        }
        arr = default;
        return false;
    }

    private static bool TryGetString(JsonElement obj, string name, out string result)
    {
        if (TryGetPropertyIgnoreCase(obj, name, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            result = prop.GetString() ?? string.Empty;
            return true;
        }
        result = string.Empty;
        return false;
    }

    private static string GetString(JsonElement obj, string name)
        => TryGetString(obj, name, out var s) ? s : string.Empty;

    private static int GetInt(JsonElement obj, params string[] names)
    {
        foreach (var n in names)
        {
            if (TryGetPropertyIgnoreCase(obj, n, out var prop))
            {
                if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var i)) return i;
                if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out var dbl)) return (int)Math.Round(dbl); // 3.0 / 1e1 style numbers
                if (prop.ValueKind == JsonValueKind.String && int.TryParse(prop.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var si)) return si;
                if (prop.ValueKind == JsonValueKind.String && double.TryParse(prop.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var sdbl)) return (int)Math.Round(sdbl);
            }
        }
        return 0;
    }

    private static decimal GetDecimal(JsonElement obj, params string[] names)
    {
        foreach (var n in names)
        {
            if (TryGetPropertyIgnoreCase(obj, n, out var prop))
            {
                if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDecimal(out var d)) return d;
                if (prop.ValueKind == JsonValueKind.String && decimal.TryParse(prop.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var sd)) return sd;
            }
        }
        return 0m;
    }

    private static bool GetBool(JsonElement obj, string name)
    {
        if (TryGetPropertyIgnoreCase(obj, name, out var prop))
        {
            if (prop.ValueKind == JsonValueKind.True) return true;
            if (prop.ValueKind == JsonValueKind.False) return false;
            if (prop.ValueKind == JsonValueKind.String && bool.TryParse(prop.GetString(), out var b)) return b;
        }
        return false;
    }

    private static DateOnly ParseDateOnly(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return default;
        if (DateOnly.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto)) return DateOnly.FromDateTime(dto.Date);
        return default;
    }

    private static string FormatShortDate(string raw)
    {
        var d = ParseDateOnly(raw);
        return d == default ? raw : d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private static string FallbackIfEmpty(string value, string fallback)
        => string.IsNullOrWhiteSpace(value) ? fallback : value;
}

public sealed class AppAcquisitionRow
{
    public DateOnly Date { get; set; }
    public string Market { get; set; } = string.Empty;
    public string AcquisitionType { get; set; } = string.Empty;
    public string StoreClient { get; set; } = string.Empty;
    public string OsVersion { get; set; } = string.Empty;
    public int Quantity { get; set; }
}

public sealed class InAppAcquisitionRow
{
    public DateOnly Date { get; set; }
    public string AddOnId { get; set; } = string.Empty;
    public string AddOnName { get; set; } = string.Empty;
    public string AcquisitionType { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal RevenueUsd { get; set; }
}
