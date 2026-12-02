using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PartnerPulse.Helpers;
using PartnerPulse.Models;
using PartnerPulse.Services;
using PartnerPulse.Views;

namespace PartnerPulse;

public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\PartnerPulse.SingleInstance.v1";
    private const string ActivateEventName = @"Local\PartnerPulse.ActivateEvent.v1";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _activateEvent;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Any(a => a.Equals("--smoke-test", StringComparison.OrdinalIgnoreCase)))
        {
            RunSmokeTest();
            return;
        }

        int previewIdx = Array.FindIndex(e.Args, a => a.Equals("--render-preview", StringComparison.OrdinalIgnoreCase));
        if (previewIdx >= 0)
        {
            var outDir = previewIdx + 1 < e.Args.Length
                ? e.Args[previewIdx + 1]
                : Path.Combine(AppContext.BaseDirectory, "preview");
            RenderPreviews(outDir);
            return;
        }

        _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
        if (!createdNew)
        {
            try
            {
                using var existingEvent = EventWaitHandle.OpenExisting(ActivateEventName);
                existingEvent.Set();
            }
            catch
            {
                // Existing instance may still be initializing or shutting down.
            }

            _instanceMutex.Dispose();
            _instanceMutex = null;
            Shutdown(0);
            return;
        }

        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        var watcherThread = new Thread(WaitForActivationSignal)
        {
            IsBackground = true,
            Name = "PartnerPulse.SingleInstanceActivation"
        };
        watcherThread.Start();

        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    private void WaitForActivationSignal()
    {
        while (_activateEvent != null)
        {
            try
            {
                if (!_activateEvent.WaitOne()) continue;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            Dispatcher.BeginInvoke(() =>
            {
                if (MainWindow == null) return;
                if (!MainWindow.IsVisible) MainWindow.Show();
                if (MainWindow.WindowState == WindowState.Minimized)
                {
                    MainWindow.WindowState = WindowState.Normal;
                }
                MainWindow.Activate();
                MainWindow.Topmost = true;
                MainWindow.Topmost = false;
                MainWindow.Focus();
            });
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _activateEvent?.Dispose();
        _activateEvent = null;

        if (_instanceMutex != null)
        {
            try { _instanceMutex.ReleaseMutex(); } catch { }
            _instanceMutex.Dispose();
            _instanceMutex = null;
        }

        base.OnExit(e);
    }

    private void RenderPreviews(string outputDir)
    {
        try
        {
            Directory.CreateDirectory(outputDir);
            var win = new MainWindow(skipAutoInit: true)
            {
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Width = 1366,
                Height = 768,
                Left = -20000,
                Top = -20000
            };
            MainWindow = win;
            win.Show();

            win.ViewModel.IsDarkTheme = true;
            win.ViewModel.ShowOnboarding = true;
            win.ViewModel.OnboardingStep = 1;
            CaptureWindow(win, Path.Combine(outputDir, "01_onboarding.png"));

            win.ViewModel.OnboardingStep = 2;
            CaptureWindow(win, Path.Combine(outputDir, "04_onboarding_step2.png"));

            win.ViewModel.EnterDemoDashboard();
            win.ViewModel.IsDarkTheme = true;
            win.ViewModel.IsAcqDetailsOpen = true;
            CaptureWindow(win, Path.Combine(outputDir, "02_overview_dark.png"));

            win.ViewModel.IsAcqDetailsOpen = false;
            win.ViewModel.ActiveTab = "Acquisitions";
            CaptureWindow(win, Path.Combine(outputDir, "05_acquisitions_dark.png"));

            win.ViewModel.ActiveTab = "Reviews";
            CaptureWindow(win, Path.Combine(outputDir, "06_reviews_dark.png"));

            win.ViewModel.ActiveTab = "Overview";
            win.ViewModel.IsDarkTheme = false;
            CaptureWindow(win, Path.Combine(outputDir, "03_overview_light.png"));

            win.Close();
            Shutdown(0);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"PREVIEW_FAIL: {ex}");
            Shutdown(1);
        }
    }

    private static void CaptureWindow(Window window, string filePath)
    {
        window.UpdateLayout();
        if (window.Content is FrameworkElement root)
        {
            root.Measure(new Size(window.Width, window.Height));
            root.Arrange(new Rect(0, 0, window.Width, window.Height));
            root.UpdateLayout();

            var rtb = new RenderTargetBitmap((int)window.Width, (int)window.Height, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(filePath);
            encoder.Save(fs);
        }
    }

    private void RunSmokeTest()
    {
        try
        {
            var demoApps = DemoDataService.GetDemoApps();
            var demoSnap = DemoDataService.CreateSnapshot(demoApps[0].ProductId, 30);
            if (demoSnap.TotalAcquisitions <= 0 || demoSnap.AddOns.Count == 0)
            {
                throw new InvalidOperationException("DemoDataService returned empty snapshot.");
            }

            if (!SmartCredentialParser.IsValidGuid("11111111-2222-3333-4444-555555555555"))
            {
                throw new InvalidOperationException("SmartCredentialParser GUID validation failed.");
            }

            var tempFile = Path.Combine(Path.GetTempPath(), $"partnerpulse_smoke_{Guid.NewGuid():N}.dpapi");
            try
            {
                var store = new SecureCredentialStore(tempFile);
                var creds = new PartnerCredentials
                {
                    TenantId = "00000000-0000-0000-0000-000000000001",
                    ClientId = "00000000-0000-0000-0000-000000000002",
                    ClientSecret = "smoke-secret",
                    ManualProductIds = "9MSQBZTPGWX6"
                };
                store.Save(creds);
                var loaded = store.Load();
                if (loaded is null || loaded.ClientSecret != "smoke-secret")
                {
                    throw new InvalidOperationException("DPAPI round-trip failed.");
                }
                store.Delete();
            }
            finally
            {
                if (File.Exists(tempFile)) File.Delete(tempFile);
            }

            Console.WriteLine("SMOKE_OK");
            Shutdown(0);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"SMOKE_FAIL: {ex.Message}");
            Shutdown(1);
        }
    }
}
