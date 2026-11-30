using System.Windows;
using System.Windows.Controls;
using PartnerPulse.ViewModels;

namespace PartnerPulse.Views;

public partial class OnboardingView : UserControl
{
    private bool _syncingSecret;
    private bool _secretVisible;

    public OnboardingView()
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
            WizardSecretBox.Password = secret;
            WizardSecretPlainBox.Text = secret;
            _syncingSecret = false;
        }
    }

    private void OnToggleSecretClick(object sender, RoutedEventArgs e)
    {
        _secretVisible = !_secretVisible;
        if (_secretVisible)
        {
            WizardSecretPlainBox.Text = WizardSecretBox.Password;
            WizardSecretBox.Visibility = Visibility.Collapsed;
            WizardSecretPlainBox.Visibility = Visibility.Visible;
            if (Vm != null) ToggleSecretBtn.Content = Vm.L["HideSecret"];
        }
        else
        {
            WizardSecretBox.Password = WizardSecretPlainBox.Text;
            WizardSecretPlainBox.Visibility = Visibility.Collapsed;
            WizardSecretBox.Visibility = Visibility.Visible;
            if (Vm != null) ToggleSecretBtn.Content = Vm.L["ShowSecret"];
        }
    }

    private void OnWizardSecretChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingSecret) return;
        _syncingSecret = true;
        WizardSecretPlainBox.Text = WizardSecretBox.Password;
        _syncingSecret = false;
        Vm?.NotifyClientSecretChanged();
    }

    private void OnWizardSecretPlainChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingSecret) return;
        _syncingSecret = true;
        WizardSecretBox.Password = WizardSecretPlainBox.Text;
        _syncingSecret = false;
        Vm?.NotifyClientSecretChanged();
    }

    private async void OnWizardTestClick(object sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        await Vm.TestConnectionAsync(WizardSecretBox.Password);
    }

    private async void OnWizardSaveConnectClick(object sender, RoutedEventArgs e)
    {
        if (Vm == null) return;
        await Vm.SaveAndConnectAsync(WizardSecretBox.Password, fromWizard: true);
    }
}
