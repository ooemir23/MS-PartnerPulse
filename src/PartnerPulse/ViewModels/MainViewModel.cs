using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using PartnerPulse.Helpers;
using PartnerPulse.Models;
using PartnerPulse.Services;

namespace PartnerPulse.ViewModels;

public sealed class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Predicate<object?>? _canExecute;

    public RelayCommand(Action<object?> execute, Predicate<object?>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;
    public void Execute(object? parameter) => _execute(parameter);
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

public sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly SecureCredentialStore _credentialStore;
    private readonly PartnerCenterApiClient _apiClient;
    private readonly NotificationService _notifications;

    private bool _showOnboarding;
    private int _onboardingStep = 1;
    private bool _isDarkTheme = true;
    private string _activeTab = "Overview";
    private int _selectedRangeDays = 30;
    private bool _isCustomRange;
    private DateTime _customStartDate = DateTime.Today.AddDays(-14);
    private DateTime _customEndDate = DateTime.Today;
    private bool _isAutoRefreshEnabled;
    private bool _isNotificationsEnabled = true;
    private readonly DispatcherTimer _autoRefreshTimer;
    private readonly DispatcherTimer _backgroundAlertTimer;
    private string _replySupportEmail = string.Empty;
    private string _favoriteProductId = string.Empty;
    private CancellationTokenSource? _refreshCts;
    private AppPortfolioItem? _selectedProduct;
    private DashboardSnapshot _snapshot;
    private bool _isLoading;
    private bool _isConnected;
    private bool _isEditingConnection;
    private bool _isAcqDetailsOpen;
    private string _statusMessage = string.Empty;
    private string _errorMessage = string.Empty;
    private bool _isDragOver;
    private bool _suppressSelectionRefresh;

    private string _tenantId = string.Empty;
    private string _clientId = string.Empty;
    private string _manualProductIds = string.Empty;
    private CredentialFieldState _tenantFieldState = CredentialFieldState.None;
    private CredentialFieldState _clientFieldState = CredentialFieldState.None;
    private CredentialFieldState _secretFieldState = CredentialFieldState.None;

    public MainViewModel()
        : this(new SecureCredentialStore(), new PartnerCenterApiClient())
    {
    }

    public MainViewModel(SecureCredentialStore credentialStore, PartnerCenterApiClient apiClient)
    {
        _credentialStore = credentialStore;
        _apiClient = apiClient;
        _notifications = new NotificationService(headless: Application.Current == null);
        _replySupportEmail = _credentialStore.LoadSupportEmail();
        _favoriteProductId = _credentialStore.LoadFavoriteProductId();
        L = new LocalizationService();
        L.PropertyChanged += (_, _) => NotifyLocalizationBindings();

        _showOnboarding = !_credentialStore.HasSavedCredentials();

        if (_credentialStore.HasSavedCredentials())
        {
            var cached = _credentialStore.LoadCachedSnapshot();
            if (cached != null && !string.IsNullOrWhiteSpace(cached.ProductId))
            {
                _isConnected = true;
                _snapshot = cached;
                _selectedProduct = new AppPortfolioItem
                {
                    ProductId = cached.ProductId,
                    DisplayName = cached.ProductName,
                    Status = "In Microsoft Store",
                    IsFavorite = cached.ProductId.Equals(_favoriteProductId, StringComparison.OrdinalIgnoreCase)
                };
                Products = new ObservableCollection<AppPortfolioItem>(new[] { _selectedProduct });
            }
            else
            {
                _isConnected = true;
                _snapshot = new DashboardSnapshot
                {
                    SourceLabel = "Live Partner Center",
                    RangeDays = _selectedRangeDays
                };
                Products = new ObservableCollection<AppPortfolioItem>();
                _selectedProduct = null;
            }
        }
        else
        {
            Products = new ObservableCollection<AppPortfolioItem>(DemoDataService.GetDemoApps());
            _selectedProduct = Products.First();
            _snapshot = DemoDataService.CreateSnapshot(_selectedProduct.ProductId, _selectedRangeDays);
        }

        _autoRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _autoRefreshTimer.Tick += async (_, _) =>
        {
            if (IsAutoRefreshEnabled && IsConnected && !IsLoading)
            {
                await RefreshAsync(forceRefresh: true);
            }
        };

        _backgroundAlertTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        _backgroundAlertTimer.Tick += async (_, _) =>
        {
            if (IsNotificationsEnabled && !IsAutoRefreshEnabled && IsConnected && !IsLoading)
            {
                await RefreshAsync(forceRefresh: true);
            }
        };
        if (_isNotificationsEnabled && Application.Current != null)
        {
            _backgroundAlertTimer.Start();
        }

        SwitchTabCommand = new RelayCommand(p => { if (p is string tab) ActiveTab = tab; });
        SetRangeCommand = new RelayCommand(async p =>
        {
            var raw = p?.ToString();
            if (string.Equals(raw, "custom", StringComparison.OrdinalIgnoreCase))
            {
                IsCustomRange = true;
                return;
            }
            if (int.TryParse(raw, out var d))
            {
                IsCustomRange = false;
                SelectedRangeDays = d;
                await RefreshAsync();
            }
        });
        ApplyCustomRangeCommand = new RelayCommand(async _ =>
        {
            IsCustomRange = true;
            await RefreshAsync();
        });
        ToggleAutoRefreshCommand = new RelayCommand(_ => IsAutoRefreshEnabled = !IsAutoRefreshEnabled);
        ToggleNotificationsCommand = new RelayCommand(_ => IsNotificationsEnabled = !IsNotificationsEnabled);
        ExportCsvCommand = new RelayCommand(_ => ExportCsv());
        ToggleReviewReplyCommand = new RelayCommand(p =>
        {
            if (p is ReviewItem item) item.IsReplyBoxOpen = !item.IsReplyBoxOpen;
        });
        SendReviewReplyCommand = new RelayCommand(async p =>
        {
            if (p is ReviewItem item) await SendReviewReplyAsync(item);
        });
        RefreshCommand = new RelayCommand(async _ => await RefreshAsync(forceRefresh: true));
        ToggleLanguageCommand = new RelayCommand(_ => L.Toggle());
        ToggleThemeCommand = new RelayCommand(_ => IsDarkTheme = !IsDarkTheme);
        ImportCsvCommand = new RelayCommand(_ => ImportCsv());
        SwitchToDemoCommand = new RelayCommand(_ => EnterDemoDashboard());
        OpenWebPortalCommand = new RelayCommand(_ => { ErrorMessage = string.Empty; ShowOnboarding = false; ActiveTab = "WebPortal"; });
        SignOutCommand = new RelayCommand(_ => SignOutSession());
        ReconnectSavedCommand = new RelayCommand(async _ => await ReconnectSavedAsync());
        DisconnectCommand = new RelayCommand(_ => DisconnectCredentials());
        OpenPartnerCenterCommand = new RelayCommand(_ => OpenUrl("https://partner.microsoft.com/en-us/dashboard/account/v3/usermanagement"));
        OpenUrlCommand = new RelayCommand(p => { if (p is string url) OpenUrl(url); });
        LaunchWizardCommand = new RelayCommand(_ => { ErrorMessage = string.Empty; StatusMessage = string.Empty; OnboardingStep = 1; ShowOnboarding = true; });
        ToggleEditConnectionCommand = new RelayCommand(_ => IsEditingConnection = !IsEditingConnection);
        ToggleAcqDetailsCommand = new RelayCommand(_ => IsAcqDetailsOpen = !IsAcqDetailsOpen);
        ToggleFavoriteProductCommand = new RelayCommand(p => ToggleFavoriteProduct(p as AppPortfolioItem ?? SelectedProduct));
        GoToStepCommand = new RelayCommand(p => { if (int.TryParse(p?.ToString(), out var s)) OnboardingStep = Math.Clamp(s, 1, 3); });
        FinishOnboardingCommand = new RelayCommand(_ => { ShowOnboarding = false; ActiveTab = "Overview"; });
        CopyTransferCodeCommand = new RelayCommand(_ => CopyTransferCode());
        ToggleShowTransferCodeCommand = new RelayCommand(_ => ShowTransferCode = !ShowTransferCode);
        ToggleTransferQrCommand = new RelayCommand(_ => ToggleTransferQr());
        RefreshReleaseStatusCommand = new RelayCommand(async _ => await RefreshReleaseStatusAsync());
        _transferQrHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _transferQrHideTimer.Tick += (_, _) => HideTransferQr();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action<bool>? ThemeChanged;

    public LocalizationService L { get; }
    public ObservableCollection<AppPortfolioItem> Products { get; }

    public ICommand SwitchTabCommand { get; }
    public ICommand SetRangeCommand { get; }
    public ICommand ApplyCustomRangeCommand { get; }
    public ICommand ToggleAutoRefreshCommand { get; }
    public ICommand ToggleNotificationsCommand { get; }
    public ICommand ExportCsvCommand { get; }
    public ICommand ToggleReviewReplyCommand { get; }
    public ICommand SendReviewReplyCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand ToggleLanguageCommand { get; }
    public ICommand ToggleThemeCommand { get; }
    public ICommand ImportCsvCommand { get; }
    public ICommand SwitchToDemoCommand { get; }
    public ICommand OpenWebPortalCommand { get; }
    public ICommand SignOutCommand { get; }
    public ICommand ReconnectSavedCommand { get; }
    public ICommand DisconnectCommand { get; }
    public ICommand OpenPartnerCenterCommand { get; }
    public ICommand OpenUrlCommand { get; }
    public ICommand LaunchWizardCommand { get; }
    public ICommand ToggleEditConnectionCommand { get; }
    public ICommand ToggleAcqDetailsCommand { get; }
    public ICommand ToggleFavoriteProductCommand { get; }
    public ICommand GoToStepCommand { get; }
    public ICommand FinishOnboardingCommand { get; }
    public ICommand CopyTransferCodeCommand { get; }
    public ICommand ToggleShowTransferCodeCommand { get; }
    public ICommand ToggleTransferQrCommand { get; }
    public ICommand RefreshReleaseStatusCommand { get; }

    private string _releaseStatusText = string.Empty;
    public string ReleaseStatusText
    {
        get => _releaseStatusText;
        private set { _releaseStatusText = value; OnPropertyChanged(); }
    }

    /// <summary>Reads the Store submission state of the selected app (live version, pending submission, rejection reasons).</summary>
    private async Task RefreshReleaseStatusAsync()
    {
        var creds = _credentialStore.Load();
        if (creds == null || !creds.IsValid() || SelectedProduct == null)
        {
            ReleaseStatusText = L["TransferCodeMissingCreds"];
            return;
        }

        try
        {
            var status = await _apiClient.GetReleaseStatusAsync(creds, SelectedProduct.ProductId);
            var lines = new List<string> { $"{L[status.StateKey]}" };
            if (status.LiveVersion.Length > 0) lines.Add($"{L["ReleaseLive"]}: {status.LiveVersion}");
            if (status.HasPending) lines.Add($"{L["ReleasePending"]}: {status.PendingVersion}");
            lines.AddRange(status.Errors);
            ReleaseStatusText = string.Join(Environment.NewLine, lines);
        }
        catch (Exception ex)
        {
            ReleaseStatusText = string.Format(L["ReleaseUnavailable"], ex.Message);
        }
    }

    // The QR holds the client secret: shown only on demand and auto-hidden after 60 s.
    private readonly DispatcherTimer _transferQrHideTimer;
    private ImageSource? _transferQrImage;
    public ImageSource? TransferQrImage => _transferQrImage;
    public bool IsTransferQrVisible => _transferQrImage != null;

    private void ToggleTransferQr()
    {
        if (IsTransferQrVisible)
        {
            HideTransferQr();
            return;
        }

        var creds = _credentialStore.Load();
        if (creds == null || !creds.IsValid())
        {
            ErrorMessage = L["TransferCodeMissingCreds"];
            return;
        }

        _transferQrImage = CreateQrImage(CredentialTransferCodec.Encode(creds));
        _transferQrHideTimer.Stop();
        _transferQrHideTimer.Start();
        OnPropertyChanged(nameof(TransferQrImage));
        OnPropertyChanged(nameof(IsTransferQrVisible));
    }

    private void HideTransferQr()
    {
        _transferQrHideTimer.Stop();
        _transferQrImage = null;
        OnPropertyChanged(nameof(TransferQrImage));
        OnPropertyChanged(nameof(IsTransferQrVisible));
    }

    private ImageSource? _androidAppQrImage;

    /// <summary>QR to the Android APK on GitHub Releases. Only a link: the Store app never downloads or installs anything itself.</summary>
    public ImageSource AndroidAppQrImage => _androidAppQrImage ??= CreateQrImage(AppLinks.ApkDownloadUrl);
    public string AndroidReleasePageUrl => AppLinks.ReleasesPageUrl;

    private static ImageSource CreateQrImage(string text)
    {
        var png = QRCoder.PngByteQRCodeHelper.GetQRCode(text, QRCoder.QRCodeGenerator.ECCLevel.M, 8);
        var image = new System.Windows.Media.Imaging.BitmapImage();
        using var ms = new MemoryStream(png);
        image.BeginInit();
        image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        image.StreamSource = ms;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private bool _showTransferCode;
    public bool ShowTransferCode
    {
        get => _showTransferCode;
        set
        {
            if (_showTransferCode == value) return;
            _showTransferCode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(MobileTransferCode));
        }
    }

    public string MobileTransferCode
    {
        get
        {
            var creds = _credentialStore.Load();
            if (creds == null || !creds.IsValid()) return string.Empty;
            var code = CredentialTransferCodec.Encode(creds);
            return _showTransferCode ? code : (code.Length > 18 ? $"{code[..12]}••••••••••••{code[^6..]}" : "••••••••••••");
        }
    }

    private void CopyTransferCode()
    {
        var creds = _credentialStore.Load();
        if (creds == null || !creds.IsValid())
        {
            ErrorMessage = L["TransferCodeMissingCreds"];
            return;
        }

        var code = CredentialTransferCodec.Encode(creds);
        Clipboard.SetText(code);
        ErrorMessage = string.Empty;
        StatusMessage = L["TransferCodeCopied"];
    }

    public bool ShowOnboarding
    {
        get => _showOnboarding;
        set { if (_showOnboarding != value) { _showOnboarding = value; OnPropertyChanged(); } }
    }

    public int OnboardingStep
    {
        get => _onboardingStep;
        set
        {
            if (_onboardingStep == value) return;
            _onboardingStep = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsOnbStep1));
            OnPropertyChanged(nameof(IsOnbStep2));
            OnPropertyChanged(nameof(IsOnbStep3));
        }
    }

    public bool IsOnbStep1 => _onboardingStep == 1;
    public bool IsOnbStep2 => _onboardingStep == 2;
    public bool IsOnbStep3 => _onboardingStep == 3;

    public bool IsDarkTheme
    {
        get => _isDarkTheme;
        set
        {
            if (_isDarkTheme == value) return;
            _isDarkTheme = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ThemeButtonLabel));
            OnPropertyChanged(nameof(ThemeIconGlyph));
            ApplyThemeDictionary(value);
            ThemeChanged?.Invoke(value);
        }
    }

    public string ThemeButtonLabel => _isDarkTheme ? L["ThemeLight"] : L["ThemeDark"];
    public string ThemeIconGlyph => _isDarkTheme ? "\uE706" : "\uE708";

    public string ActiveTab
    {
        get => _activeTab;
        set
        {
            if (_activeTab == value) return;
            _activeTab = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsOverviewTab));
            OnPropertyChanged(nameof(IsAcquisitionsTab));
            OnPropertyChanged(nameof(IsAddOnsTab));
            OnPropertyChanged(nameof(IsReviewsTab));
            OnPropertyChanged(nameof(IsHealthTab));
            OnPropertyChanged(nameof(IsWebPortalTab));
            OnPropertyChanged(nameof(IsConnectTab));
            OnPropertyChanged(nameof(IsDataLoadingOverlayVisible));
        }
    }

    public bool IsOverviewTab => _activeTab == "Overview";
    public bool IsAcquisitionsTab => _activeTab == "Acquisitions";
    public bool IsAddOnsTab => _activeTab == "AddOns";
    public bool IsReviewsTab => _activeTab == "Reviews";
    public bool IsHealthTab => _activeTab == "Health";
    public bool IsWebPortalTab => _activeTab == "WebPortal";
    public bool IsConnectTab => _activeTab == "Connect";

    public int SelectedRangeDays
    {
        get => _selectedRangeDays;
        set
        {
            if (_selectedRangeDays == value) return;
            _selectedRangeDays = value;
            OnPropertyChanged();
            NotifyRangeProps();
        }
    }

    public bool IsCustomRange
    {
        get => _isCustomRange;
        set
        {
            if (_isCustomRange == value) return;
            _isCustomRange = value;
            OnPropertyChanged();
            NotifyRangeProps();
        }
    }

    public DateTime CustomStartDate
    {
        get => _customStartDate;
        set { _customStartDate = value; OnPropertyChanged(); }
    }

    public DateTime CustomEndDate
    {
        get => _customEndDate;
        set { _customEndDate = value; OnPropertyChanged(); }
    }

    public bool IsAutoRefreshEnabled
    {
        get => _isAutoRefreshEnabled;
        set
        {
            if (_isAutoRefreshEnabled == value) return;
            _isAutoRefreshEnabled = value;
            if (value) _autoRefreshTimer.Start(); else _autoRefreshTimer.Stop();
            OnPropertyChanged();
        }
    }

    public bool IsNotificationsEnabled
    {
        get => _isNotificationsEnabled;
        set
        {
            if (_isNotificationsEnabled == value) return;
            _isNotificationsEnabled = value;
            if (value && Application.Current != null)
            {
                _backgroundAlertTimer.Start();
                StatusMessage = L.Language == AppLanguage.Tr
                    ? "Masaüstü bildirimleri açıldı (5 dakikada bir kontrol edilir)."
                    : "Desktop notifications enabled (checks every 5 minutes).";
                _notifications.ShowNotification(
                    "MS PartnerPulse",
                    L.Language == AppLanguage.Tr
                        ? "Bildirimler aktif. Yeni indirme, satış veya yorum geldiğinde burada bilgilendirileceksiniz."
                        : "Notifications active. You will be alerted here when new installs, sales, or reviews arrive.");
            }
            else
            {
                _backgroundAlertTimer.Stop();
                StatusMessage = L.Language == AppLanguage.Tr
                    ? "Masaüstü bildirimleri kapatıldı."
                    : "Desktop notifications disabled.";
            }
            OnPropertyChanged();
        }
    }

    public void NotifyMinimizedToTray()
    {
        if (!IsNotificationsEnabled) return;
        _notifications.ShowNotification(
            "MS PartnerPulse",
            L.Language == AppLanguage.Tr
                ? "Uygulama saatin yanında arka planda çalışıyor. Yeni indirme ve satışlarda bildirim alacaksınız; kapatmak için sağ tıklayıp Çıkış'a basın."
                : "Running in the background tray for install/sales alerts. Right-click the tray icon and choose Exit to quit.");
    }

    public void ConfigureTrayActions(Action onOpen, Action onRefresh, Action onExit)
        => _notifications.ConfigureTrayActions(onOpen, onRefresh, onExit);

    public void DisposeNotifications() => _notifications.Dispose();

    public string ReplySupportEmail
    {
        get => _replySupportEmail;
        set
        {
            if (_replySupportEmail == value) return;
            _replySupportEmail = value;
            _credentialStore.SaveSupportEmail(value);
            OnPropertyChanged();
        }
    }

    private void NotifyRangeProps()
    {
        OnPropertyChanged(nameof(IsRange1));
        OnPropertyChanged(nameof(IsRange7));
        OnPropertyChanged(nameof(IsRange30));
        OnPropertyChanged(nameof(IsRange90));
        OnPropertyChanged(nameof(IsRangeCustom));
    }

    public bool IsRange1 => !_isCustomRange && _selectedRangeDays == 1;
    public bool IsRange7 => !_isCustomRange && _selectedRangeDays == 7;
    public bool IsRange30 => !_isCustomRange && _selectedRangeDays == 30;
    public bool IsRange90 => !_isCustomRange && _selectedRangeDays == 90;
    public bool IsRangeCustom => _isCustomRange;

    public AppPortfolioItem? SelectedProduct
    {
        get => _selectedProduct;
        set
        {
            if (ReferenceEquals(_selectedProduct, value)) return;
            _selectedProduct = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsSelectedProductFavorite));
            OnPropertyChanged(nameof(SelectedProductFavoriteGlyph));
            if (value != null && !_suppressSelectionRefresh)
            {
                _ = RefreshAsync();
            }
        }
    }

    public bool IsSelectedProductFavorite => _selectedProduct?.IsFavorite == true;
    public string SelectedProductFavoriteGlyph => IsSelectedProductFavorite ? "\uE735" : "\uE734";

    public DashboardSnapshot Snapshot
    {
        get => _snapshot;
        private set
        {
            _snapshot = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(AcquisitionsFormatted));
            OnPropertyChanged(nameof(RevenueFormatted));
            OnPropertyChanged(nameof(RatingFormatted));
            OnPropertyChanged(nameof(ActiveDevicesFormatted));
            OnPropertyChanged(nameof(AddOnCountSummary));
            OnPropertyChanged(nameof(SourcePillText));
            OnPropertyChanged(nameof(LastUpdatedText));
            OnPropertyChanged(nameof(HasReviews));
            OnPropertyChanged(nameof(HasAddOns));
            OnPropertyChanged(nameof(HasMarkets));
            OnPropertyChanged(nameof(HasOsVersions));
            OnPropertyChanged(nameof(HasFailures));
            OnPropertyChanged(nameof(NetRevenueSummary));
            OnPropertyChanged(nameof(AcquisitionsDeltaText));
            OnPropertyChanged(nameof(StorePageViewsFormatted));
            OnPropertyChanged(nameof(ConversionRateFormatted));
            OnPropertyChanged(nameof(TotalUsageFormatted));
            OnPropertyChanged(nameof(AvgUsageFormatted));
            OnPropertyChanged(nameof(UsageSummaryText));
        }
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (_isLoading == value) return;
            _isLoading = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsNotLoading));
            OnPropertyChanged(nameof(IsDataLoadingOverlayVisible));
        }
    }

    public bool IsNotLoading => !IsLoading;
    public bool IsDataLoadingOverlayVisible => IsLoading && !IsConnectTab && !IsWebPortalTab;

    public bool IsConnected
    {
        get => _isConnected;
        private set
        {
            _isConnected = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SourcePillText));
            OnPropertyChanged(nameof(ShowConnectedSummary));
            OnPropertyChanged(nameof(ShowConnectionForm));
            OnPropertyChanged(nameof(ShowCloseEditButton));
            OnPropertyChanged(nameof(MobileTransferCode));
        }
    }

    public bool IsEditingConnection
    {
        get => _isEditingConnection;
        set
        {
            if (_isEditingConnection == value) return;
            _isEditingConnection = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ShowConnectedSummary));
            OnPropertyChanged(nameof(ShowConnectionForm));
            OnPropertyChanged(nameof(ShowCloseEditButton));
            OnPropertyChanged(nameof(MobileTransferCode));
        }
    }

    public bool IsAcqDetailsOpen
    {
        get => _isAcqDetailsOpen;
        set
        {
            if (_isAcqDetailsOpen == value) return;
            _isAcqDetailsOpen = value;
            OnPropertyChanged();
        }
    }

    public bool ShowConnectedSummary => IsConnected && !IsEditingConnection;
    public bool ShowConnectionForm => !IsConnected || IsEditingConnection;
    public bool ShowCloseEditButton => IsConnected && IsEditingConnection;

    public string MaskedTenantId => MaskGuid(_tenantId);
    public string MaskedClientId => MaskGuid(_clientId);

    private static string MaskGuid(string value)
    {
        var t = (value ?? string.Empty).Trim();
        return t.Length >= 14 ? $"{t[..8]}-••••-{t[^5..]}" : t;
    }

    public bool HasSavedCredentials => _credentialStore.HasSavedCredentials();

    public bool IsDragOver
    {
        get => _isDragOver;
        set { if (_isDragOver != value) { _isDragOver = value; OnPropertyChanged(); } }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set { _statusMessage = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasStatusMessage)); }
    }

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(_statusMessage);

    public string ErrorMessage
    {
        get => _errorMessage;
        set { _errorMessage = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasErrorMessage)); }
    }

    public bool HasErrorMessage => !string.IsNullOrWhiteSpace(_errorMessage);

    public enum CredentialFieldState
    {
        None,
        Verified,
        Missing,
        InvalidFormat,
        ApiRejected
    }

    public string TenantId
    {
        get => _tenantId;
        set
        {
            if (_tenantId == value) return;
            _tenantId = value;
            _tenantFieldState = !string.IsNullOrWhiteSpace(value) && !SmartCredentialParser.IsValidGuid(value)
                ? CredentialFieldState.InvalidFormat
                : CredentialFieldState.None;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsTenantIdValid));
            OnPropertyChanged(nameof(MaskedTenantId));
            NotifyFieldStatesChanged();
        }
    }

    public string ClientId
    {
        get => _clientId;
        set
        {
            if (_clientId == value) return;
            _clientId = value;
            _clientFieldState = !string.IsNullOrWhiteSpace(value) && !SmartCredentialParser.IsValidGuid(value)
                ? CredentialFieldState.InvalidFormat
                : CredentialFieldState.None;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsClientIdValid));
            OnPropertyChanged(nameof(MaskedClientId));
            NotifyFieldStatesChanged();
        }
    }

    public string ManualProductIds
    {
        get => _manualProductIds;
        set { _manualProductIds = value; OnPropertyChanged(); }
    }

    public bool IsTenantIdValid => SmartCredentialParser.IsValidGuid(_tenantId);
    public bool IsClientIdValid => SmartCredentialParser.IsValidGuid(_clientId);

    public bool IsTenantIdVerified => _tenantFieldState == CredentialFieldState.Verified;
    public bool HasTenantIdError => _tenantFieldState is CredentialFieldState.Missing or CredentialFieldState.InvalidFormat or CredentialFieldState.ApiRejected;
    public string TenantIdErrorText => GetFieldErrorText(_tenantFieldState);

    public bool IsClientIdVerified => _clientFieldState == CredentialFieldState.Verified;
    public bool HasClientIdError => _clientFieldState is CredentialFieldState.Missing or CredentialFieldState.InvalidFormat or CredentialFieldState.ApiRejected;
    public string ClientIdErrorText => GetFieldErrorText(_clientFieldState);

    public bool IsClientSecretVerified => _secretFieldState == CredentialFieldState.Verified;
    public bool HasClientSecretError => _secretFieldState is CredentialFieldState.Missing or CredentialFieldState.InvalidFormat or CredentialFieldState.ApiRejected;
    public string ClientSecretErrorText => GetFieldErrorText(_secretFieldState);

    public void NotifyClientSecretChanged()
    {
        if (_secretFieldState != CredentialFieldState.None)
        {
            _secretFieldState = CredentialFieldState.None;
            NotifyFieldStatesChanged();
        }
    }

    private string GetFieldErrorText(CredentialFieldState state) => state switch
    {
        CredentialFieldState.Missing => L["FieldMissing"],
        CredentialFieldState.InvalidFormat => L["FieldInvalidGuid"],
        CredentialFieldState.ApiRejected => L["FieldApiRejected"],
        _ => string.Empty
    };

    private void NotifyFieldStatesChanged()
    {
        OnPropertyChanged(nameof(IsTenantIdVerified));
        OnPropertyChanged(nameof(HasTenantIdError));
        OnPropertyChanged(nameof(TenantIdErrorText));
        OnPropertyChanged(nameof(IsClientIdVerified));
        OnPropertyChanged(nameof(HasClientIdError));
        OnPropertyChanged(nameof(ClientIdErrorText));
        OnPropertyChanged(nameof(IsClientSecretVerified));
        OnPropertyChanged(nameof(HasClientSecretError));
        OnPropertyChanged(nameof(ClientSecretErrorText));
    }

    public string AcquisitionsFormatted => Snapshot.TotalAcquisitions.ToString("N0");
    public string RevenueFormatted => $"${Snapshot.TotalAddOnRevenueUsd:0.00}";
    public string RatingFormatted => Snapshot.TotalReviews > 0 ? $"{Snapshot.AverageRating:0.0} ★" : "—";
    public string StorePageViewsFormatted => Snapshot.StorePageViews.ToString("N0");
    public string ConversionRateFormatted => Snapshot.StorePageViews > 0 && Snapshot.FunnelConvertedCount > 0
        ? (L.Language == AppLanguage.Tr ? $"%{Snapshot.ConversionRatePercent:0.0}" : $"{Snapshot.ConversionRatePercent:0.0}%")
        : "—";
    public string ActiveDevicesFormatted => Snapshot.ActiveDevicesOptIn.ToString("N0");
    public string TotalUsageFormatted => L.Language == AppLanguage.Tr ? $"{Snapshot.TotalUsageMinutes:0.#} dk" : $"{Snapshot.TotalUsageMinutes:0.#} min";
    public string AvgUsageFormatted => L.Language == AppLanguage.Tr ? $"{Snapshot.AvgUsageMinutesPerDevice:0.#} dk" : $"{Snapshot.AvgUsageMinutesPerDevice:0.#} min";
    public string UsageSummaryText => Snapshot.TotalUsageMinutes > 0
        ? (L.Language == AppLanguage.Tr
            ? $"Toplam {Snapshot.TotalUsageMinutes:0.#} dk · Ort. {Snapshot.AvgUsageMinutesPerDevice:0.#} dk/cihaz"
            : $"Total {Snapshot.TotalUsageMinutes:0.#}m · Avg {Snapshot.AvgUsageMinutesPerDevice:0.#}m/device")
        : L["KpiActiveSub"];
    public string AddOnCountSummary => $"{Snapshot.TotalAddOnQuantity} {(L.Language == AppLanguage.Tr ? "satış" : "orders")} · {L["NetRevenuePrefix"]} ${Snapshot.EstimatedNetRevenueUsd:0.00}";
    public string NetRevenueSummary => $"{L["NetRevenuePrefix"]} ${Snapshot.EstimatedNetRevenueUsd:0.00}";
    public string AcquisitionsDeltaText
    {
        get
        {
            if (Snapshot.PreviousPeriodAcquisitions <= 0) return L["KpiClickHint"];
            var pct = Math.Round((Snapshot.TotalAcquisitions - Snapshot.PreviousPeriodAcquisitions) * 100.0 / Snapshot.PreviousPeriodAcquisitions);
            var sign = pct >= 0 ? "+" : "";
            var label = L.Language == AppLanguage.Tr ? "önceki döneme göre" : "vs prev period";
            return $"{sign}{pct:0}% {label} · {L["KpiClickHint"]}";
        }
    }
    public string LastUpdatedText => Snapshot.FetchedAt.ToString("HH:mm");
    public bool HasReviews => Snapshot.Reviews.Count > 0;
    public bool HasAddOns => Snapshot.AddOns.Count > 0;
    public bool HasMarkets => Snapshot.Markets.Count > 0;
    public bool HasOsVersions => Snapshot.OsVersions.Count > 0;
    public bool HasFailures => Snapshot.Failures.Count > 0;

    public Color PrimaryChartColor => Color.FromRgb(0x3B, 0x82, 0xF6);
    public Color RevenueChartColor => Color.FromRgb(0x22, 0xC5, 0x5E);

    public string SourcePillText => Snapshot.SourceLabel switch
    {
        "Live Partner Center" => L["ModeLive"],
        "CSV Import" => L["ModeCsv"],
        _ => L["ModeDemo"]
    };

    public async Task InitializeAsync()
    {
        var saved = _credentialStore.Load();
        if (saved != null && saved.IsValid())
        {
            ShowOnboarding = false;
            TenantId = saved.TenantId;
            ClientId = saved.ClientId;
            ManualProductIds = saved.ManualProductIds;
            IsConnected = true;
            IsEditingConnection = false;
            await ConnectAndLoadLiveAsync(saved, saveEncrypted: false, fromWizard: false);
        }
        else
        {
            ShowOnboarding = true;
            OnboardingStep = 1;
            LoadDemoDataOnly();
        }
    }

    public (bool Success, string? ExtractedSecret) TrySmartPaste(string clipboardText)
    {
        ErrorMessage = string.Empty;
        var parsed = SmartCredentialParser.TryParse(clipboardText);
        if (!parsed.Success)
        {
            ErrorMessage = L["SmartPasteEmpty"];
            return (false, null);
        }

        if (!string.IsNullOrWhiteSpace(parsed.TenantId)) TenantId = parsed.TenantId;
        if (!string.IsNullOrWhiteSpace(parsed.ClientId)) ClientId = parsed.ClientId;
        if (!string.IsNullOrWhiteSpace(parsed.ProductIds)) ManualProductIds = parsed.ProductIds;

        StatusMessage = L["SmartPasteOk"];
        return (true, string.IsNullOrWhiteSpace(parsed.ClientSecret) ? null : parsed.ClientSecret);
    }

    private bool ValidateCredentialsInput(string clientSecret, out PartnerCredentials creds)
    {
        creds = BuildCredentials(clientSecret);
        var issues = new List<string>();
        bool isTr = L.Language == AppLanguage.Tr;

        if (string.IsNullOrWhiteSpace(creds.TenantId))
        {
            _tenantFieldState = CredentialFieldState.Missing;
            issues.Add($"Tenant ID ({L["FieldMissing"]})");
        }
        else if (!SmartCredentialParser.IsValidGuid(creds.TenantId))
        {
            _tenantFieldState = CredentialFieldState.InvalidFormat;
            issues.Add($"Tenant ID ({L["FieldInvalidGuid"]})");
        }
        else
        {
            _tenantFieldState = CredentialFieldState.None;
        }

        if (string.IsNullOrWhiteSpace(creds.ClientId))
        {
            _clientFieldState = CredentialFieldState.Missing;
            issues.Add($"Client ID ({L["FieldMissing"]})");
        }
        else if (!SmartCredentialParser.IsValidGuid(creds.ClientId))
        {
            _clientFieldState = CredentialFieldState.InvalidFormat;
            issues.Add($"Client ID ({L["FieldInvalidGuid"]})");
        }
        else
        {
            _clientFieldState = CredentialFieldState.None;
        }

        if (string.IsNullOrWhiteSpace(creds.ClientSecret))
        {
            _secretFieldState = CredentialFieldState.Missing;
            issues.Add($"Client Secret ({L["FieldMissing"]})");
        }
        else
        {
            _secretFieldState = CredentialFieldState.None;
        }

        NotifyFieldStatesChanged();

        if (issues.Count > 0)
        {
            ErrorMessage = isTr
                ? $"Eksik veya hatalı alanlar: {string.Join(", ", issues)}."
                : $"Missing or invalid fields: {string.Join(", ", issues)}.";
            return false;
        }

        return true;
    }

    private void SetAllFieldsVerified()
    {
        _tenantFieldState = CredentialFieldState.Verified;
        _clientFieldState = CredentialFieldState.Verified;
        _secretFieldState = CredentialFieldState.Verified;
        NotifyFieldStatesChanged();
    }

    private void ApplyApiErrorFieldStates(string rawError)
    {
        var lower = (rawError ?? string.Empty).ToLowerInvariant();
        _tenantFieldState = CredentialFieldState.None;
        _clientFieldState = CredentialFieldState.None;
        _secretFieldState = CredentialFieldState.None;

        if (lower.Contains("aadsts90002") || (lower.Contains("tenant") && lower.Contains("not found")))
        {
            _tenantFieldState = CredentialFieldState.ApiRejected;
        }
        else if (lower.Contains("aadsts700016") || lower.Contains("application with identifier"))
        {
            _clientFieldState = CredentialFieldState.ApiRejected;
        }
        else if (lower.Contains("aadsts7000215") || lower.Contains("aadsts7000222") || lower.Contains("invalid client secret"))
        {
            _secretFieldState = CredentialFieldState.ApiRejected;
        }
        else if (lower.Contains("403") || lower.Contains("forbidden") || lower.Contains("unauthorized"))
        {
            _tenantFieldState = CredentialFieldState.Verified;
            _clientFieldState = CredentialFieldState.Verified;
            _secretFieldState = CredentialFieldState.Verified;
        }

        NotifyFieldStatesChanged();
    }

    public async Task TestConnectionAsync(string clientSecret)
    {
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        if (!ValidateCredentialsInput(clientSecret, out var creds))
        {
            return;
        }

        IsLoading = true;
        try
        {
            var res = await _apiClient.TestConnectionAsync(creds, forceTokenRefresh: true);
            if (res.Success)
            {
                SetAllFieldsVerified();
                StatusMessage = FormatConnectionSuccessMessage(res);
            }
            else
            {
                ApplyApiErrorFieldStates(res.Message);
                ErrorMessage = SmartCredentialParser.FormatFriendlyAuthError(res.Message, L.Language);
            }
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task SaveAndConnectAsync(string clientSecret, bool fromWizard = false)
    {
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        if (!ValidateCredentialsInput(clientSecret, out var creds))
        {
            return;
        }

        await ConnectAndLoadLiveAsync(creds, saveEncrypted: true, fromWizard: fromWizard);
    }

    private async Task ConnectAndLoadLiveAsync(PartnerCredentials creds, bool saveEncrypted, bool fromWizard)
    {
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;
        IsLoading = true;
        try
        {
            var result = await _apiClient.TestConnectionAsync(creds);
            if (!result.Success)
            {
                ApplyApiErrorFieldStates(result.Message);
                ErrorMessage = SmartCredentialParser.FormatFriendlyAuthError(result.Message, L.Language);
                return;
            }

            SetAllFieldsVerified();

            if (saveEncrypted)
            {
                _credentialStore.Save(creds);
                OnPropertyChanged(nameof(HasSavedCredentials));
            }

            StatusMessage = L.Language == AppLanguage.Tr
                ? "Kimlik doğrulandı ve şifreli kaydedildi. Store verileri yükleniyor..."
                : "Credentials verified and saved encrypted. Loading Store analytics...";

            IsConnected = true;
            IsEditingConnection = false;
            _suppressSelectionRefresh = true;
            try
            {
                var ordered = OrderPortfolioApps(result.Apps);
                Products.Clear();
                foreach (var app in ordered)
                {
                    Products.Add(app);
                }

                if (Products.Count == 0)
                {
                    ErrorMessage = L.Language == AppLanguage.Tr
                        ? "Bağlantı doğrulandı ancak uygulama listesi boş döndü. Store Product ID (ör. 9MSQBZTPGWX6) ekleyip tekrar deneyin."
                        : "Connected, but no apps were listed. Add your Store Product ID (e.g. 9MSQBZTPGWX6) and try again.";
                    return;
                }

                _selectedProduct = Products[0];
                OnPropertyChanged(nameof(SelectedProduct));
                OnPropertyChanged(nameof(IsSelectedProductFavorite));
                OnPropertyChanged(nameof(SelectedProductFavoriteGlyph));
            }
            finally
            {
                _suppressSelectionRefresh = false;
            }

            var targetProduct = _selectedProduct;
            var (startD, endD) = GetEffectiveDateRange();
            var fetched = await _apiClient.FetchDashboardAsync(creds, targetProduct.ProductId, targetProduct.DisplayName, startD, endD);
            if (ReferenceEquals(_selectedProduct, targetProduct))
            {
                Snapshot = fetched;
                _credentialStore.SaveCachedSnapshot(Snapshot);
            }
            StatusMessage = FormatConnectionSuccessMessage(result);

            if (fromWizard)
            {
                OnboardingStep = 3;
            }
            else
            {
                ShowOnboarding = false;
                ActiveTab = "Overview";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = string.Empty;
            ErrorMessage = SmartCredentialParser.FormatFriendlyAuthError(ex.Message, L.Language);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private List<AppPortfolioItem> OrderPortfolioApps(IEnumerable<AppPortfolioItem> source)
    {
        var list = source.ToList();
        foreach (var app in list)
        {
            app.IsFavorite = !string.IsNullOrWhiteSpace(_favoriteProductId)
                && app.ProductId.Equals(_favoriteProductId, StringComparison.OrdinalIgnoreCase);
        }

        return list
            .OrderByDescending(a => a.IsFavorite)
            .ThenByDescending(a => a.Status.Contains("In Microsoft Store", StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private void ToggleFavoriteProduct(AppPortfolioItem? item)
    {
        if (item == null) return;

        bool makeFavorite = !item.IsFavorite;
        _favoriteProductId = makeFavorite ? item.ProductId : string.Empty;
        _credentialStore.SaveFavoriteProductId(_favoriteProductId);

        _suppressSelectionRefresh = true;
        try
        {
            foreach (var app in Products)
            {
                app.IsFavorite = makeFavorite && ReferenceEquals(app, item);
            }

            if (makeFavorite)
            {
                int idx = Products.IndexOf(item);
                if (idx > 0)
                {
                    Products.Move(idx, 0);
                }
                _selectedProduct = item;
                OnPropertyChanged(nameof(SelectedProduct));
            }
            OnPropertyChanged(nameof(IsSelectedProductFavorite));
            OnPropertyChanged(nameof(SelectedProductFavoriteGlyph));
        }
        finally
        {
            _suppressSelectionRefresh = false;
        }

        if (makeFavorite && !string.Equals(Snapshot.ProductId, item.ProductId, StringComparison.OrdinalIgnoreCase))
        {
            _ = RefreshAsync();
        }
    }

    private string FormatConnectionSuccessMessage(ConnectionTestResult result)
    {
        if (L.Language == AppLanguage.Tr && result.Apps.Count > 0)
        {
            return $"Bağlantı başarılı. {result.Apps.Count} uygulama bulundu.";
        }
        return result.Message;
    }

    private (DateOnly Start, DateOnly End) GetEffectiveDateRange()
    {
        if (_isCustomRange)
        {
            var s = DateOnly.FromDateTime(_customStartDate.Date);
            var e = DateOnly.FromDateTime(_customEndDate.Date);
            return e < s ? (e, s) : (s, e);
        }

        var end = DateOnly.FromDateTime(DateTime.UtcNow.Date);
        var start = end.AddDays(-Math.Max(1, _selectedRangeDays) + 1);
        return (start, end);
    }

    public async Task RefreshAsync(bool forceRefresh = false)
    {
        ErrorMessage = string.Empty;
        if (SelectedProduct == null) return;

        var (startD, endD) = GetEffectiveDateRange();

        if (!IsConnected)
        {
            Snapshot = DemoDataService.CreateSnapshot(SelectedProduct.ProductId, startD, endD);
            return;
        }

        var creds = _credentialStore.Load();
        if (creds == null || !creds.IsValid())
        {
            EnterDemoDashboard();
            return;
        }

        _refreshCts?.Cancel();
        _refreshCts?.Dispose();
        var cts = new CancellationTokenSource();
        _refreshCts = cts;

        IsLoading = true;
        try
        {
            var prev = Snapshot;
            var next = await _apiClient.FetchDashboardAsync(creds, SelectedProduct.ProductId, SelectedProduct.DisplayName, startD, endD, cts.Token, forceRefresh);
            Snapshot = next;
            _credentialStore.SaveCachedSnapshot(Snapshot);
            CheckAndNotifyChanges(prev, next);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer range or refresh selection.
        }
        catch (Exception ex)
        {
            StatusMessage = string.Empty;
            ErrorMessage = SmartCredentialParser.FormatFriendlyAuthError(ex.Message, L.Language);
        }
        finally
        {
            if (ReferenceEquals(_refreshCts, cts))
            {
                IsLoading = false;
            }
        }
    }

    public async Task SendReviewReplyAsync(ReviewItem review)
    {
        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;

        if (!IsConnected)
        {
            ErrorMessage = L.Language == AppLanguage.Tr
                ? "Yoruma yanıt göndermek için canlı Partner Center API bağlantısı gereklidir."
                : "A live Partner Center API connection is required to reply to reviews.";
            return;
        }

        if (SelectedProduct == null || string.IsNullOrWhiteSpace(review.Id))
        {
            ErrorMessage = L.Language == AppLanguage.Tr
                ? "Bu yorum için geçerli Review ID bulunamadı."
                : "No valid Review ID was found for this review.";
            return;
        }

        if (string.IsNullOrWhiteSpace(ReplySupportEmail) || !ReplySupportEmail.Contains('@'))
        {
            ErrorMessage = L.Language == AppLanguage.Tr
                ? "Lütfen geçerli bir Destek E-postası (Support Email) girin."
                : "Please enter a valid Support Email address.";
            return;
        }

        if (string.IsNullOrWhiteSpace(review.DraftReply))
        {
            ErrorMessage = L.Language == AppLanguage.Tr
                ? "Yanıt metni boş olamaz."
                : "Reply text cannot be empty.";
            return;
        }

        var creds = _credentialStore.Load();
        if (creds == null || !creds.IsValid())
        {
            ErrorMessage = L.Language == AppLanguage.Tr
                ? "Kayıtlı API kimlik bilgisi bulunamadı."
                : "Saved API credentials not found.";
            return;
        }

        IsLoading = true;
        try
        {
            await _apiClient.SubmitReviewResponseAsync(
                creds,
                SelectedProduct.ProductId,
                review.Id,
                review.DraftReply,
                ReplySupportEmail,
                review.IsPublicReply);

            review.HasDeveloperResponse = true;
            review.DeveloperResponseText = review.DraftReply.Trim();
            review.ResponseDate = DateTime.Today.ToString("yyyy-MM-dd");
            review.IsReplyBoxOpen = false;
            review.DraftReply = string.Empty;
            StatusMessage = L.Language == AppLanguage.Tr
                ? "Yorum yanıtınız Microsoft Store'a gönderildi."
                : "Your review reply was submitted to Microsoft Store.";
        }
        catch (Exception ex)
        {
            ErrorMessage = SmartCredentialParser.FormatFriendlyAuthError(ex.Message, L.Language);
        }
        finally
        {
            IsLoading = false;
        }
    }

    public void ImportCsvFromPath(string filePath)
    {
        try
        {
            ErrorMessage = string.Empty;
            IsConnected = false;
            var snap = CsvReportImporter.ImportFile(filePath);
            Products.Clear();
            Products.Add(new AppPortfolioItem { ProductId = snap.ProductId, DisplayName = snap.ProductName, Status = "CSV" });
            _selectedProduct = Products[0];
            OnPropertyChanged(nameof(SelectedProduct));
            Snapshot = snap;
            StatusMessage = snap.StatusNotice;
            ShowOnboarding = false;
            ActiveTab = "Overview";
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    private void ImportCsv()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "CSV Reports (*.csv;*.tsv)|*.csv;*.tsv|All files (*.*)|*.*",
            Title = L["ImportCsv"]
        };

        if (dialog.ShowDialog() == true)
        {
            ImportCsvFromPath(dialog.FileName);
        }
    }

    public void EnterDemoDashboard()
    {
        ErrorMessage = string.Empty;
        LoadDemoDataOnly();
        ShowOnboarding = false;
        ActiveTab = "Overview";
    }

    private void LoadDemoDataOnly()
    {
        IsConnected = false;
        Products.Clear();
        foreach (var app in DemoDataService.GetDemoApps())
        {
            Products.Add(app);
        }
        _selectedProduct = Products[0];
        OnPropertyChanged(nameof(SelectedProduct));
        Snapshot = DemoDataService.CreateSnapshot(_selectedProduct.ProductId, _selectedRangeDays);
        StatusMessage = string.Empty;
    }

    private void SignOutSession()
    {
        ErrorMessage = string.Empty;
        IsEditingConnection = false;
        IsAutoRefreshEnabled = false;
        _apiClient.ClearCache();
        LoadDemoDataOnly();
        ActiveTab = "Connect";
        StatusMessage = L.Language == AppLanguage.Tr
            ? "Oturum kapatıldı. Kayıtlı API anahtarınız cihazda şifreli olarak saklanıyor; tek tıkla tekrar açabilirsiniz."
            : "Signed out. Your encrypted API credentials remain saved locally for one-click sign-in.";
    }

    private async Task ReconnectSavedAsync()
    {
        var saved = _credentialStore.Load();
        if (saved == null || !saved.IsValid())
        {
            ErrorMessage = L.Language == AppLanguage.Tr
                ? "Kayıtlı oturum bulunamadı."
                : "No saved credentials found.";
            return;
        }

        TenantId = saved.TenantId;
        ClientId = saved.ClientId;
        ManualProductIds = saved.ManualProductIds;
        await ConnectAndLoadLiveAsync(saved, saveEncrypted: false, fromWizard: false);
    }

    private void DisconnectCredentials()
    {
        IsAutoRefreshEnabled = false;
        _apiClient.ClearCache();
        _credentialStore.Delete();
        ReplySupportEmail = string.Empty;
        _favoriteProductId = string.Empty;
        OnPropertyChanged(nameof(HasSavedCredentials));
        TenantId = string.Empty;
        ClientId = string.Empty;
        ManualProductIds = string.Empty;
        LoadDemoDataOnly();
        StatusMessage = L.Language == AppLanguage.Tr
            ? "Kayıtlı yerel API anahtarı cihazdan kalıcı olarak silindi."
            : "Saved local API credentials permanently deleted from this device.";
    }

    private PartnerCredentials BuildCredentials(string clientSecret) => new()
    {
        TenantId = TenantId.Trim(),
        ClientId = ClientId.Trim(),
        ClientSecret = clientSecret,
        ManualProductIds = ManualProductIds.Trim()
    };

    private static void ApplyThemeDictionary(bool isDark)
    {
        if (Application.Current == null) return;
        var merged = Application.Current.Resources.MergedDictionaries;
        var themeUri = new Uri(isDark ? "Styles/ThemeDark.xaml" : "Styles/ThemeLight.xaml", UriKind.Relative);
        var existingTheme = merged.FirstOrDefault(d => d.Source != null && d.Source.OriginalString.Contains("Theme", StringComparison.OrdinalIgnoreCase));
        var nextDict = new ResourceDictionary { Source = themeUri };
        if (existingTheme != null)
        {
            int idx = merged.IndexOf(existingTheme);
            merged[idx] = nextDict;
        }
        else
        {
            merged.Insert(0, nextDict);
        }
    }

    private static void OpenUrl(string url)
    {
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                !uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell launch errors on locked environments.
        }
    }

    private void CheckAndNotifyChanges(DashboardSnapshot previous, DashboardSnapshot current)
    {
        if (!IsNotificationsEnabled) return;
        if (!string.Equals(previous.SourceLabel, "Live Partner Center", StringComparison.Ordinal)) return;
        if (!string.Equals(previous.ProductId, current.ProductId, StringComparison.OrdinalIgnoreCase)) return;
        if (previous.RangeDays != current.RangeDays) return;

        bool isTr = L.Language == AppLanguage.Tr;
        var alerts = new List<string>();

        // Per-day comparison (see MetricDeltaCalculator): rolling-window totals shrink and hide new sales.
        var delta0 = MetricDeltaCalculator.Compute(MetricDeltaCalculator.CreateBaseline(previous), current);
        int addOnDiff = delta0.NewAddOns;
        decimal revDiff = Math.Max(0m, current.TotalAddOnRevenueUsd - previous.TotalAddOnRevenueUsd);
        if (addOnDiff > 0)
        {
            alerts.Add(isTr
                ? $"Yeni Pro / Abone satışı! (+{Math.Max(1, addOnDiff)} adet, +${Math.Max(0m, revDiff):0.00})"
                : $"New Pro / Subscription sale! (+{Math.Max(1, addOnDiff)} order, +${Math.Max(0m, revDiff):0.00})");
        }

        var delta = MetricDeltaCalculator.Compute(MetricDeltaCalculator.CreateBaseline(previous), current);
        int acqDiff = delta.NewAcquisitions;
        if (acqDiff > 0)
        {
            alerts.Add(isTr
                ? $"+{acqDiff} yeni indirme (Toplam: {current.TotalAcquisitions})"
                : $"+{acqDiff} new install(s) (Total: {current.TotalAcquisitions})");
        }

        int revCountDiff = delta.NewReviews;
        if (revCountDiff > 0)
        {
            alerts.Add(isTr
                ? $"+{revCountDiff} yeni kullanıcı yorumu"
                : $"+{revCountDiff} new customer review(s)");
        }

        if (alerts.Count > 0)
        {
            _notifications.ShowNotification(
                $"MS PartnerPulse — {current.ProductName}",
                string.Join(" | ", alerts));
        }
    }

    private void ExportCsv()
    {
        try
        {
            var dialog = new SaveFileDialog
            {
                Filter = "CSV File (*.csv)|*.csv",
                FileName = $"MSPartnerPulse_{Snapshot.ProductId}_{DateTime.Today:yyyyMMdd}.csv",
                Title = L["ExportCsv"]
            };

            if (dialog.ShowDialog() != true) return;

            var sb = new StringBuilder();
            sb.AppendLine("Date,Country,DeviceOS,StoreClient,Type,Quantity");
            foreach (var row in Snapshot.AcquisitionDetails)
            {
                sb.AppendLine($"\"{row.DateFormatted}\",\"{row.MarketName.Replace("\"", "\"\"")}\",\"{row.OsVersion.Replace("\"", "\"\"")}\",\"{row.StoreClient.Replace("\"", "\"\"")}\",\"{row.AcquisitionType.Replace("\"", "\"\"")}\",{row.Quantity}");
            }

            File.WriteAllText(dialog.FileName, sb.ToString(), new UTF8Encoding(true));
            StatusMessage = L.Language == AppLanguage.Tr
                ? $"Rapor dışa aktarıldı: {Path.GetFileName(dialog.FileName)}"
                : $"Report exported: {Path.GetFileName(dialog.FileName)}";
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    private void NotifyLocalizationBindings()
    {
        OnPropertyChanged(nameof(SourcePillText));
        OnPropertyChanged(nameof(ThemeButtonLabel));
        OnPropertyChanged(nameof(AddOnCountSummary));
        OnPropertyChanged(nameof(NetRevenueSummary));
        OnPropertyChanged(nameof(AcquisitionsDeltaText));
        OnPropertyChanged(nameof(StorePageViewsFormatted));
        OnPropertyChanged(nameof(ConversionRateFormatted));
        OnPropertyChanged(nameof(TotalUsageFormatted));
        OnPropertyChanged(nameof(AvgUsageFormatted));
        OnPropertyChanged(nameof(UsageSummaryText));
        NotifyFieldStatesChanged();
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
