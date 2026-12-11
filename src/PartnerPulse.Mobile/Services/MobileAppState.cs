using PartnerPulse.Helpers;
using PartnerPulse.Models;
using PartnerPulse.Services;

namespace PartnerPulse.Mobile.Services;

public sealed class MobileAppState
{
    private readonly PartnerCenterApiClient _apiClient;
    private readonly MobileCredentialStore _store;
    private readonly MobileNotificationService _notifications;
    private readonly AppUpdateService _updates;
    private PartnerCredentials? _activeCredentials;
    private CancellationTokenSource? _refreshCts;
    private bool _initialized;

    public MobileAppState(
        PartnerCenterApiClient apiClient,
        MobileCredentialStore store,
        MobileNotificationService notifications,
        AppUpdateService updates,
        LocalizationService localization)
    {
        _updates = updates;
        _apiClient = apiClient;
        _store = store;
        _notifications = notifications;
        L = localization;

        IsDarkTheme = _store.LoadIsDarkTheme();
        IsNotificationsEnabled = _store.LoadIsNotificationsEnabled();
        L.Language = _store.LoadLanguage() == "en" ? AppLanguage.En : AppLanguage.Tr;
        SupportEmail = _store.LoadSupportEmail();
        FavoriteProductId = _store.LoadFavoriteProductId();

        Products = DemoDataService.GetDemoApps().ToList();
        SelectedProduct = Products.FirstOrDefault();
        Snapshot = DemoDataService.CreateSnapshot(SelectedProduct?.ProductId ?? "demo", 30);
    }

    public event Action? StateChanged;

    public LocalizationService L { get; }
    public bool IsDarkTheme { get; private set; }
    public string ActiveTab { get; private set; } = "Overview";
    public int SelectedRangeDays { get; private set; } = 30;
    public bool IsCustomRange { get; private set; }
    public DateTime CustomStartDate { get; set; } = DateTime.Today.AddDays(-14);
    public DateTime CustomEndDate { get; set; } = DateTime.Today;

    public bool IsInitializing { get; private set; } = true;

    /// <summary>True when the last live snapshot was loaded from disk: the UI can show it instantly while the refresh runs.</summary>
    public bool HasCachedData { get; private set; }
    public bool IsNotificationsEnabled { get; private set; } = true;
    public bool IsLoading { get; private set; }
    public bool IsConnected { get; private set; }
    public bool IsDemoMode { get; private set; }
    public bool IsCsvMode { get; private set; }
    public bool HasSavedCredentials { get; private set; }

    public string StatusMessage { get; private set; } = string.Empty;
    public string ErrorMessage { get; private set; } = string.Empty;
    public string SupportEmail { get; private set; } = string.Empty;
    public string FavoriteProductId { get; private set; } = string.Empty;

    public List<AppPortfolioItem> Products { get; private set; }
    public AppPortfolioItem? SelectedProduct { get; private set; }
    public DashboardSnapshot Snapshot { get; private set; }

    public PartnerCredentials? ActiveCredentials => _activeCredentials;

    public ReleaseStatus? Release { get; private set; }
    public string ReleaseError { get; private set; } = string.Empty;
    public bool IsReleaseLoading { get; private set; }

    public async Task RefreshReleaseAsync()
    {
        if (_activeCredentials == null || SelectedProduct == null || IsDemoMode || IsCsvMode || IsReleaseLoading) return;
        IsReleaseLoading = true;
        ReleaseError = string.Empty;
        Notify();
        try
        {
            Release = await _apiClient.GetReleaseStatusAsync(_activeCredentials, SelectedProduct.ProductId);
        }
        catch (Exception ex)
        {
            Release = null;
            ReleaseError = string.Format(L["ReleaseUnavailable"], ex.Message);
        }
        finally
        {
            IsReleaseLoading = false;
            Notify();
        }
    }

    public AppUpdateInfo? AvailableUpdate { get; private set; }
    public bool IsUpdating { get; private set; }
    public string CurrentVersionText => AppUpdateService.CurrentVersion.ToString(3);

    /// <summary>Silent on startup (errors ignored); manual checks report the result.</summary>
    public async Task CheckForUpdatesAsync(bool manual)
    {
        try
        {
            AvailableUpdate = await _updates.CheckAsync();
            if (manual && AvailableUpdate == null)
                StatusMessage = string.Format(L["UpdateUpToDate"], CurrentVersionText);
        }
        catch (Exception ex)
        {
            if (manual) ErrorMessage = string.Format(L["UpdateCheckFailed"], ex.Message);
        }
        Notify();
    }

    public async Task InstallUpdateAsync()
    {
        if (AvailableUpdate == null || IsUpdating) return;
        IsUpdating = true;
        ErrorMessage = string.Empty;
        Notify();
        try
        {
            await _updates.DownloadAndInstallAsync(AvailableUpdate);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            IsUpdating = false;
            Notify();
        }
    }

    public string ModePillText
    {
        get
        {
            if (IsInitializing || (IsLoading && !IsConnected && !IsDemoMode))
                return L["ModeConnecting"];
            if (IsCsvMode) return L["ModeCsv"];
            if (IsConnected && !IsDemoMode) return L["ModeLive"];
            return L["ModeDemo"];
        }
    }

    public async Task InitializeAsync()
    {
        if (_initialized) return;
        _initialized = true;
        IsInitializing = true;
        Notify();

        try
        {
            var saved = await _store.LoadCredentialsAsync();
            HasSavedCredentials = saved != null && saved.IsValid();
            if (HasSavedCredentials && saved != null)
            {
                _activeCredentials = saved;
                IsDemoMode = false;
                if (IsNotificationsEnabled)
                {
                    await _notifications.EnsurePermissionAsync();
                }
                var cached = _store.LoadSnapshotCache();
                if (cached != null)
                {
                    Snapshot = cached;
                    if (cached.RangeDays > 0) SelectedRangeDays = cached.RangeDays;
                    HasCachedData = true;
                    IsInitializing = false;
                    Notify();
                    Products = new List<AppPortfolioItem> { new() { ProductId = cached.ProductId, DisplayName = cached.ProductName } };
                    SelectedProduct = Products[0];
                }
                await ConnectWithCredentialsAsync(saved, saveToStore: false);
                StartBackgroundMonitor(); // also on failure: the worker connects on its own once the network is back
            }
            else
            {
                LoadDemo();
            }
        }
        finally
        {
            IsInitializing = false;
            Notify();
        }

        _ = CheckForUpdatesAsync(manual: false);
    }

    public void SetTab(string tab)
    {
        if (ActiveTab != tab)
        {
            ActiveTab = tab;
            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;
            Notify();
        }
    }

    public void ToggleTheme()
    {
        IsDarkTheme = !IsDarkTheme;
        _store.SaveIsDarkTheme(IsDarkTheme);
        Notify();
    }

    public void ToggleLanguage()
    {
        L.Toggle();
        _store.SaveLanguage(L.Language == AppLanguage.En ? "en" : "tr");
        Notify();
    }

    public void ClearMessages()
    {
        StatusMessage = string.Empty;
        ErrorMessage = string.Empty;
        Notify();
    }

    public async Task SetRangeDaysAsync(int days)
    {
        SelectedRangeDays = days;
        IsCustomRange = false;
        Notify();
        await RefreshAsync(forceRefresh: false);
    }

    public async Task ApplyCustomRangeAsync(DateTime start, DateTime end)
    {
        if (start > end) (start, end) = (end, start);
        CustomStartDate = start;
        CustomEndDate = end;
        IsCustomRange = true;
        Notify();
        await RefreshAsync(forceRefresh: false);
    }

    public async Task SelectProductAsync(string productId)
    {
        var found = Products.FirstOrDefault(p => string.Equals(p.ProductId, productId, StringComparison.OrdinalIgnoreCase));
        if (found != null)
        {
            SelectedProduct = found;
            Notify();
            await RefreshAsync(forceRefresh: false);
        }
    }

    public void ToggleFavorite(string productId)
    {
        FavoriteProductId = string.Equals(FavoriteProductId, productId, StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : productId;
        _store.SaveFavoriteProductId(FavoriteProductId);
        SortProducts();
        Notify();
    }

    public async Task<(bool Ok, string Message)> ApplyTransferCodeAsync(string rawCode)
    {
        if (!CredentialTransferCodec.TryDecode(rawCode, out var creds, out var errorKey))
        {
            var error = L[errorKey];
            ErrorMessage = error;
            StatusMessage = string.Empty;
            Notify();
            return (false, error);
        }

        return await ConnectWithCredentialsAsync(creds, saveToStore: true);
    }

    public async Task<(bool Ok, string Message)> ConnectWithCredentialsAsync(PartnerCredentials creds, bool saveToStore = true)
    {
        if (!creds.IsValid())
        {
            ErrorMessage = L["CredsRequired"];
            Notify();
            return (false, ErrorMessage);
        }

        IsLoading = true;
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        Notify();

        try
        {
            var test = await _apiClient.TestConnectionAsync(creds, forceTokenRefresh: true);
            if (!test.Success)
            {
                ErrorMessage = test.Message;
                return (false, test.Message);
            }

            if (saveToStore)
            {
                await _store.SaveCredentialsAsync(creds);
            }

            _activeCredentials = creds;
            HasSavedCredentials = true;
            IsConnected = true;
            IsDemoMode = false;
            IsCsvMode = false;

            var apps = test.Apps.ToList();
            foreach (var manualId in creds.ParseManualProductIds())
            {
                if (!apps.Any(a => string.Equals(a.ProductId, manualId, StringComparison.OrdinalIgnoreCase)))
                {
                    apps.Add(new AppPortfolioItem { ProductId = manualId, DisplayName = $"Store App ({manualId})", Status = "Manual" });
                }
            }

            if (apps.Count > 0)
            {
                Products = apps;
                SortProducts();
                SelectedProduct = Products.FirstOrDefault(p => string.Equals(p.ProductId, SelectedProduct?.ProductId, StringComparison.OrdinalIgnoreCase))
                                  ?? Products.First();
            }

            await RefreshInternalAsync(forceRefresh: true);
            StartBackgroundMonitor();
            StatusMessage = L["ConnectedOk"];
            return (true, StatusMessage);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            return (false, ex.Message);
        }
        finally
        {
            IsLoading = false;
            Notify();
        }
    }

    public async Task RefreshAsync(bool forceRefresh = true)
    {
        // Saved credentials but the startup connect failed (offline): retry the connection instead of silently doing nothing.
        if (!IsConnected && !IsDemoMode && !IsCsvMode && _activeCredentials != null)
        {
            await ConnectWithCredentialsAsync(_activeCredentials, saveToStore: false);
            return;
        }

        _refreshCts?.Cancel();
        _refreshCts?.Dispose();
        var cts = new CancellationTokenSource();
        _refreshCts = cts;

        IsLoading = true;
        ErrorMessage = string.Empty;
        Notify();

        try
        {
            await RefreshInternalAsync(forceRefresh, cts.Token);
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer timeframe/product selection
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
        finally
        {
            if (_refreshCts == cts)
            {
                IsLoading = false;
                Notify();
            }
        }
    }

    private async Task RefreshInternalAsync(bool forceRefresh, CancellationToken ct = default)
    {
        if (IsCsvMode) return;

        var productId = SelectedProduct?.ProductId ?? "demo";
        if (IsConnected && !IsDemoMode && _activeCredentials != null)
        {
            var productName = SelectedProduct?.DisplayName ?? productId;
            if (IsCustomRange)
            {
                Snapshot = await _apiClient.FetchDashboardAsync(
                    _activeCredentials,
                    productId,
                    productName,
                    DateOnly.FromDateTime(CustomStartDate),
                    DateOnly.FromDateTime(CustomEndDate),
                    ct,
                    forceRefresh);
            }
            else
            {
                var endDate = DateOnly.FromDateTime(DateTime.UtcNow.Date);
                var startDate = endDate.AddDays(-Math.Max(1, SelectedRangeDays) + 1);
                Snapshot = await _apiClient.FetchDashboardAsync(
                    _activeCredentials,
                    productId,
                    productName,
                    startDate,
                    endDate,
                    ct,
                    forceRefresh);
            }

            _store.SaveSnapshotCache(Snapshot);
        }
        else if (IsDemoMode)
        {
            Snapshot = IsCustomRange
                ? DemoDataService.CreateSnapshot(productId, DateOnly.FromDateTime(CustomStartDate), DateOnly.FromDateTime(CustomEndDate))
                : DemoDataService.CreateSnapshot(productId, SelectedRangeDays);
        }
    }

    public void LoadDemo()
    {
        HasCachedData = false;
        IsDemoMode = true;
        IsCsvMode = false;
        IsConnected = false;
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        Products = DemoDataService.GetDemoApps().ToList();
        SortProducts();
        SelectedProduct = Products.FirstOrDefault();
        Snapshot = DemoDataService.CreateSnapshot(SelectedProduct?.ProductId ?? "demo", SelectedRangeDays);
        Notify();
    }

    public void SignOut()
    {
        IsConnected = false;
        LoadDemo();
    }

    public void DeleteSavedCredentials()
    {
        _store.ClearCredentials();
        StopBackgroundMonitor();
        _activeCredentials = null;
        HasSavedCredentials = false;
        IsConnected = false;
        LoadDemo();
    }

    public async Task ImportCsvAsync()
    {
        try
        {
            var result = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = L["ImportCsv"]
            });
            if (result == null) return;

            using var stream = await result.OpenReadAsync();
            using var reader = new StreamReader(stream);
            var content = await reader.ReadToEndAsync();
            var parsed = CsvReportImporter.ParseCsv(content, result.FileName);

            IsCsvMode = true;
            IsDemoMode = false;
            Snapshot = parsed;
            ErrorMessage = string.Empty;
            StatusMessage = string.Format(L["CsvImported"], result.FileName);
            Notify();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            Notify();
        }
    }

    public async Task<(bool Ok, string Message)> SubmitReviewReplyAsync(
        ReviewItem review,
        string responseText,
        string supportEmail,
        bool isPublic)
    {
        if (string.IsNullOrWhiteSpace(responseText))
        {
            return (false, L["ReplyEmpty"]);
        }

        if (!string.IsNullOrWhiteSpace(supportEmail) && !System.Net.Mail.MailAddress.TryCreate(supportEmail.Trim(), out _))
        {
            return (false, L["ReplyEmailInvalid"]);
        }

        _store.SaveSupportEmail(supportEmail);
        SupportEmail = supportEmail;

        if (!IsConnected || _activeCredentials == null || IsDemoMode)
        {
            review.HasDeveloperResponse = true;
            review.DeveloperResponseText = responseText.Trim();
            review.ResponseDate = DateTime.Now.ToString("yyyy-MM-dd");
            Notify();
            return (true, L["ReplyDemoPreview"]);
        }

        try
        {
            var appId = SelectedProduct?.ProductId ?? string.Empty;
            await _apiClient.SubmitReviewResponseAsync(
                _activeCredentials,
                appId,
                review.Id,
                responseText.Trim(),
                supportEmail.Trim(),
                isPublic);

            review.HasDeveloperResponse = true;
            review.DeveloperResponseText = responseText.Trim();
            review.ResponseDate = DateTime.Now.ToString("yyyy-MM-dd");
            Notify();
            return (true, L["ReplySent"]);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public async Task ToggleNotificationsAsync()
    {
        if (!IsNotificationsEnabled)
        {
            var granted = await _notifications.EnsurePermissionAsync();
            IsNotificationsEnabled = granted;
            _store.SaveIsNotificationsEnabled(granted);
            if (granted) StartBackgroundMonitor();
            StatusMessage = granted
                ? (L["NotifEnabled"])
                : (L["NotifPermissionDenied"]);
            if (granted)
            {
                _notifications.ShowAlert(
                    "MS PartnerPulse",
                    L["NotifWelcome"]);
            }
        }
        else
        {
            IsNotificationsEnabled = false;
            _store.SaveIsNotificationsEnabled(false);
            StopBackgroundMonitor();
            StatusMessage = L["NotifDisabled"];
        }
        Notify();
    }

    private void StartBackgroundMonitor()
    {
        if (!IsNotificationsEnabled || _activeCredentials == null)
        {
            StopBackgroundMonitor();
            return;
        }
#if ANDROID
        try { MetricsWorker.Schedule(); } catch { /* WorkManager unavailable: alerts just won't fire */ }
#endif
    }

    private static void StopBackgroundMonitor()
    {
#if ANDROID
        try { MetricsWorker.Cancel(); } catch { }
#endif
    }

    private const int BackgroundRangeDays = 30;

    /// <summary>Called by the WorkManager job (app may be closed). Fetches the tracked app and notifies on increases. Does not touch UI state.</summary>
    public async Task RunBackgroundCheckAsync(CancellationToken ct = default)
    {
        if (!IsNotificationsEnabled) return;
        var creds = _activeCredentials ?? await _store.LoadCredentialsAsync();
        if (creds == null || !creds.IsValid()) return;

        // Tracked app: favorite, else the last app opened in the UI (from the snapshot cache).
        var cached = _store.LoadSnapshotCache();
        var productId = !string.IsNullOrWhiteSpace(FavoriteProductId) ? FavoriteProductId : cached?.ProductId;
        if (string.IsNullOrWhiteSpace(productId)) return;
        var productName = Products.FirstOrDefault(p => string.Equals(p.ProductId, productId, StringComparison.OrdinalIgnoreCase))?.DisplayName
                          ?? (cached?.ProductId == productId ? cached.ProductName : productId);

        var end = DateOnly.FromDateTime(DateTime.UtcNow.Date);
        var snapshot = await _apiClient.FetchDashboardAsync(creds, productId, productName, end.AddDays(-BackgroundRangeDays + 1), end, ct, forceRefresh: true);
        CheckAndNotifyMetricChanges(snapshot);

        try
        {
            CheckAndNotifyReleaseChange(await _apiClient.GetReleaseStatusAsync(creds, productId, ct), productName);
        }
        catch (OperationCanceledException) { throw; }
        catch { /* Submission API not available for this account: release alerts are optional */ }
    }

    private void CheckAndNotifyReleaseChange(ReleaseStatus status, string productName)
    {
        var state = $"{status.Status}|{status.PendingVersion}|{status.LiveVersion}";
        var previous = _store.LoadLastRelease(status.ProductId);
        _store.SaveLastRelease(status.ProductId, state);
        if (previous == null || previous == state) return; // first check only records the state

        var version = status.HasPending ? status.PendingVersion : status.LiveVersion;
        var detail = L[status.StateKey] + (status.IsFailed && status.Errors.Count > 0 ? $" — {status.Errors[0]}" : string.Empty);
        _notifications.ShowAlert(productName, string.Format(L["ReleaseNotifChanged"], version, detail));
    }

    private void CheckAndNotifyMetricChanges(DashboardSnapshot current)
    {
        if (string.IsNullOrWhiteSpace(current.ProductId)) return;

        var previous = _store.LoadBaseline(current.ProductId);
        _store.SaveBaseline(current.ProductId, MetricDeltaCalculator.CreateBaseline(current));
        if (previous == null) return; // first check only records the baseline

        var delta = MetricDeltaCalculator.Compute(previous, current);
        if (!delta.Any) return;

        var parts = new List<string>();
        if (delta.NewAcquisitions > 0) parts.Add(string.Format(L["NotifNewInstalls"], delta.NewAcquisitions));
        if (delta.NewAddOns > 0) parts.Add(string.Format(L["NotifNewSales"], delta.NewAddOns));
        if (delta.NewReviews > 0) parts.Add(string.Format(L["NotifNewReviews"], delta.NewReviews));

        var appTitle = string.IsNullOrWhiteSpace(current.ProductName) ? "MS PartnerPulse" : current.ProductName;
        _notifications.ShowAlert(appTitle, string.Join(" · ", parts));
    }

    private void SortProducts()
    {
        if (string.IsNullOrWhiteSpace(FavoriteProductId)) return;
        Products = Products
            .OrderByDescending(p => string.Equals(p.ProductId, FavoriteProductId, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private void Notify() => StateChanged?.Invoke();
}
