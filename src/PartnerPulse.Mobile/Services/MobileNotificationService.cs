#if ANDROID
using Android.App;
using Android.Content;
using Android.OS;
using AndroidX.Core.App;
#endif
using PartnerPulse.Services;

namespace PartnerPulse.Mobile.Services;

public sealed class MobileNotificationService
{
    private const string ChannelId = "partnerpulse_alerts";
    private readonly LocalizationService _l;
    private int _nextNotificationId = 1000;

    public MobileNotificationService(LocalizationService localization) => _l = localization;

    public async Task<bool> EnsurePermissionAsync()
    {
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(33))
            {
                var status = await Permissions.CheckStatusAsync<Permissions.PostNotifications>();
                if (status != PermissionStatus.Granted)
                {
                    status = await Permissions.RequestAsync<Permissions.PostNotifications>();
                }
                return status == PermissionStatus.Granted;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void ShowAlert(string title, string message)
    {
#if ANDROID
        try
        {
            var context = Android.App.Application.Context;
            var manager = context.GetSystemService(Context.NotificationService) as NotificationManager;
            if (manager == null) return;

            if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
            {
                var existing = manager.GetNotificationChannel(ChannelId);
                if (existing == null)
                {
                    var channel = new NotificationChannel(
                        ChannelId,
                        _l["NotifChannelName"],
                        NotificationImportance.High)
                    {
                        Description = _l["NotifChannelDesc"]
                    };
                    manager.CreateNotificationChannel(channel);
                }
            }

            var launchIntent = context.PackageManager?.GetLaunchIntentForPackage(context.PackageName ?? string.Empty);
            PendingIntent? pendingIntent = null;
            if (launchIntent != null)
            {
                launchIntent.SetFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
                var flags = PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable;
                pendingIntent = PendingIntent.GetActivity(context, 0, launchIntent, flags);
            }

            var builder = new NotificationCompat.Builder(context, ChannelId)
                .SetContentTitle(title)
                .SetContentText(message)
                .SetStyle(new NotificationCompat.BigTextStyle().BigText(message))
                .SetSmallIcon(Resource.Drawable.ic_stat_notify)
                .SetAutoCancel(true)
                .SetPriority(NotificationCompat.PriorityHigh);

            if (pendingIntent != null)
            {
                builder.SetContentIntent(pendingIntent);
            }

            manager.Notify(Interlocked.Increment(ref _nextNotificationId), builder.Build());
        }
        catch
        {
            // Ignore notification errors on restricted devices
        }
#endif
    }
}
