using Microsoft.Extensions.Logging;
using PartnerPulse.Mobile.Services;
using PartnerPulse.Services;

namespace PartnerPulse.Mobile;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                // System fonts are used in WebView CSS
            });

        builder.Services.AddMauiBlazorWebView();

#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
#endif

        builder.Services.AddSingleton<LocalizationService>();
        builder.Services.AddSingleton<PartnerCenterApiClient>();
        builder.Services.AddSingleton<MobileCredentialStore>();
        builder.Services.AddSingleton<MobileNotificationService>();
        builder.Services.AddSingleton<AppUpdateService>();
        builder.Services.AddSingleton<MobileAppState>();

        return builder.Build();
    }
}
