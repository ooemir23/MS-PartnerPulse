using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using PartnerPulse.ViewModels;

namespace PartnerPulse.Views.Pages;

public partial class WebPortalPage : UserControl
{
    private const string DefaultUrl = "https://partner.microsoft.com/en-us/dashboard/insights/analytics/store/summary";

    private readonly DispatcherTimer _autoRefreshTimer;
    private int _autoRefreshMinutes;
    private bool _isInitialized;
    private bool _isInitializing;

    public WebPortalPage()
    {
        InitializeComponent();
        _autoRefreshTimer = new DispatcherTimer();
        _autoRefreshTimer.Tick += (_, _) =>
        {
            if (_isInitialized && PortalWebView.CoreWebView2 != null)
            {
                PortalWebView.CoreWebView2.Reload();
            }
        };

        IsVisibleChanged += async (_, e) =>
        {
            if (e.NewValue is true && !_isInitialized && !_isInitializing)
            {
                await EnsureInitializedAsync();
            }
        };
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

    private async Task EnsureInitializedAsync()
    {
        _isInitializing = true;
        try
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var userDataFolder = Path.Combine(localAppData, "PartnerPulse", "WebView2");
            Directory.CreateDirectory(userDataFolder);

            var env = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
            await PortalWebView.EnsureCoreWebView2Async(env);

            PortalWebView.CoreWebView2.DownloadStarting += OnDownloadStarting;
            PortalWebView.Source = new Uri(DefaultUrl);
            _isInitialized = true;
        }
        catch (Exception ex)
        {
            WebViewErrorText.Text = $"WebView2 could not start: {ex.Message}";
            WebViewErrorPanel.Visibility = Visibility.Visible;
        }
        finally
        {
            _isInitializing = false;
        }
    }

    private void OnDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs e)
    {
        var fileName = Path.GetFileName(e.ResultFilePath);
        if (string.IsNullOrWhiteSpace(fileName)) return;

        if (!fileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) &&
            !fileName.EndsWith(".tsv", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var downloadsDir = Path.Combine(localAppData, "PartnerPulse", "Downloads");
        Directory.CreateDirectory(downloadsDir);

        var targetPath = Path.Combine(downloadsDir, fileName);
        e.ResultFilePath = targetPath;

        var op = e.DownloadOperation;
        op.StateChanged += (_, _) =>
        {
            if (op.State == CoreWebView2DownloadState.Completed)
            {
                Dispatcher.Invoke(() =>
                {
                    Vm?.ImportCsvFromPath(targetPath);
                });
            }
        };
    }

    private async void OnNavClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string url) return;
        if (!_isInitialized)
        {
            await EnsureInitializedAsync();
        }
        if (_isInitialized && PortalWebView.CoreWebView2 != null)
        {
            PortalWebView.CoreWebView2.Navigate(url);
        }
    }

    private void OnReloadClick(object sender, RoutedEventArgs e)
    {
        if (_isInitialized && PortalWebView.CoreWebView2 != null)
        {
            PortalWebView.CoreWebView2.Reload();
        }
    }

    private void OnToggleAutoRefreshClick(object sender, RoutedEventArgs e)
    {
        _autoRefreshMinutes = _autoRefreshMinutes switch
        {
            0 => 5,
            5 => 15,
            _ => 0
        };

        _autoRefreshTimer.Stop();
        if (_autoRefreshMinutes > 0)
        {
            _autoRefreshTimer.Interval = TimeSpan.FromMinutes(_autoRefreshMinutes);
            _autoRefreshTimer.Start();
        }

        if (Vm != null)
        {
            AutoRefreshBtn.Content = _autoRefreshMinutes switch
            {
                5 => Vm.L["WebAuto5m"],
                15 => Vm.L["WebAuto15m"],
                _ => Vm.L["WebAutoOff"]
            };
        }
    }

    private void OnOpenExternalClick(object sender, RoutedEventArgs e)
    {
        var url = _isInitialized && PortalWebView.Source != null
            ? PortalWebView.Source.AbsoluteUri
            : DefaultUrl;

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell launch errors on locked environments.
        }
    }
}
