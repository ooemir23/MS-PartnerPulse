using System.Windows;
using System.Windows.Controls;
using PartnerPulse.ViewModels;

namespace PartnerPulse.Views.Pages;

public partial class ConnectionPage : UserControl
{
    private bool _syncingSecret;
    private bool _secretVisible;

    public ConnectionPage()
    {
        InitializeComponent();
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

    private void OnSmartPasteClick(object sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        var clip = Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty;
        var (_, secret) = Vm.TrySmartPaste(clip);
        if (!string.IsNullOrWhiteSpace(secret))
        {
            _syncingSecret = true;
            ConnSecretBox.Password = secret;
            ConnSecretPlainBox.Text = secret;
            _syncingSecret = false;
        }
    }

    private void OnToggleSecretClick(object sender, RoutedEventArgs e)
    {
        _secretVisible = !_secretVisible;
        if (_secretVisible)
        {
            ConnSecretPlainBox.Text = ConnSecretBox.Password;
            ConnSecretBox.Visibility = Visibility.Collapsed;
            ConnSecretPlainBox.Visibility = Visibility.Visible;
            if (Vm != null) ToggleSecretBtn.Content = Vm.L["HideSecret"];
        }
        else
        {
            ConnSecretBox.Password = ConnSecretPlainBox.Text;
            ConnSecretPlainBox.Visibility = Visibility.Collapsed;
            ConnSecretBox.Visibility = Visibility.Visible;
            if (Vm != null) ToggleSecretBtn.Content = Vm.L["ShowSecret"];
        }
    }

    private void OnSecretChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingSecret) return;
        _syncingSecret = true;
        ConnSecretPlainBox.Text = ConnSecretBox.Password;
        _syncingSecret = false;
        Vm?.NotifyClientSecretChanged();
    }

    private void OnSecretPlainChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingSecret) return;
        _syncingSecret = true;
        ConnSecretBox.Password = ConnSecretPlainBox.Text;
        _syncingSecret = false;
        Vm?.NotifyClientSecretChanged();
    }

    private async void OnTestClick(object sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        await Vm.TestConnectionAsync(ConnSecretBox.Password);
    }

    private async void OnSaveConnectClick(object sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        await Vm.SaveAndConnectAsync(ConnSecretBox.Password, fromWizard: false);
    }
}
