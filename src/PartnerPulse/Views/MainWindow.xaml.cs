using System.IO;
using System.Windows;
using PartnerPulse.Helpers;
using PartnerPulse.ViewModels;

namespace PartnerPulse.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly bool _skipAutoInit;

    public MainWindow() : this(skipAutoInit: false)
    {
    }

    public MainWindow(bool skipAutoInit)
    {
        _skipAutoInit = skipAutoInit;
        InitializeComponent();
        _viewModel = new MainViewModel();
        _viewModel.ThemeChanged += isDark => WindowBackdropHelper.ApplyTheme(this, isDark);
        DataContext = _viewModel;

        SourceInitialized += (_, _) => WindowBackdropHelper.ApplyTheme(this, _viewModel.IsDarkTheme);
        Closed += (_, _) => _viewModel.DisposeNotifications();
        _viewModel.ConfigureTrayActions(
            onOpen: () => Dispatcher.Invoke(() =>
            {
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Show();
                Activate();
            }),
            onRefresh: () => Dispatcher.Invoke(async () => await _viewModel.RefreshAsync(forceRefresh: true)),
            onExit: () => Dispatcher.Invoke(() => Application.Current.Shutdown()));
        if (!_skipAutoInit)
        {
            Loaded += async (_, _) => await _viewModel.InitializeAsync();
        }
    }

    internal MainViewModel ViewModel => _viewModel;

    private void OnWindowDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            bool hasCsv = files != null && files.Any(f => f.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".tsv", StringComparison.OrdinalIgnoreCase));
            e.Effects = hasCsv ? DragDropEffects.Copy : DragDropEffects.None;
            _viewModel.IsDragOver = hasCsv;
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void OnWindowDragLeave(object sender, DragEventArgs e)
    {
        _viewModel.IsDragOver = false;
    }

    private void OnWindowDrop(object sender, DragEventArgs e)
    {
        _viewModel.IsDragOver = false;
        if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            var csv = files.FirstOrDefault(f => File.Exists(f) && (f.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".tsv", StringComparison.OrdinalIgnoreCase)));
            if (!string.IsNullOrWhiteSpace(csv))
            {
                _viewModel.ImportCsvFromPath(csv);
            }
        }
    }
}
