using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace PartnerPulse.Services;

/// <summary>
/// Manages the Windows system tray icon and native desktop balloon notifications for new sales, installs, and reviews.
/// </summary>
public sealed class NotificationService : IDisposable
{
    private readonly NotifyIcon? _trayIcon;
    private ContextMenuStrip? _menu;
    private bool _disposed;

    public NotificationService(bool headless = false)
    {
        if (headless) return;
        try
        {
            Icon? icon = null;
            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
            {
                icon = Icon.ExtractAssociatedIcon(exePath);
            }

            _trayIcon = new NotifyIcon
            {
                Icon = icon ?? SystemIcons.Application,
                Text = "MS PartnerPulse — Partner Center Analytics",
                Visible = true
            };
        }
        catch
        {
            _trayIcon = null;
        }
    }

    public void ConfigureTrayActions(Action onOpen, Action onRefresh, Action onExit)
    {
        if (_disposed || _trayIcon == null) return;

        _trayIcon.DoubleClick += (_, _) => onOpen();
        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) onOpen();
        };
        _menu?.Dispose();
        _menu = new ContextMenuStrip();
        _menu.Items.Add("Aç / Open", null, (_, _) => onOpen());
        _menu.Items.Add("Yenile / Refresh", null, (_, _) => onRefresh());
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Çıkış / Exit", null, (_, _) => onExit());
        _trayIcon.ContextMenuStrip = _menu;
    }

    public void ShowNotification(string title, string message)
    {
        if (_disposed || _trayIcon == null) return;
        try
        {
            _trayIcon.ShowBalloonTip(5000, title, message, ToolTipIcon.Info);
        }
        catch
        {
            // Ignore tray notification failures in restricted/headless sessions.
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        _menu?.Dispose();
    }
}
