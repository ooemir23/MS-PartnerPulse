using PartnerPulse.Mobile.Services;

namespace PartnerPulse.Mobile;

public partial class MainPage : ContentPage
{
    public MainPage()
    {
        InitializeComponent();
    }

    // Android back: return to Overview from other tabs instead of closing the app.
    protected override bool OnBackButtonPressed()
    {
        var state = Handler?.MauiContext?.Services.GetService<MobileAppState>();
        if (state != null && state.ActiveTab != "Overview")
        {
            state.SetTab("Overview");
            return true;
        }
        return base.OnBackButtonPressed();
    }
}
