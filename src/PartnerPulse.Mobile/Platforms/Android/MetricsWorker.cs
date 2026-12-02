using Android.Content;
using Android.Runtime;
using AndroidX.Work;
using PartnerPulse.Mobile.Services;

namespace PartnerPulse.Mobile;

/// <summary>
/// Runs every ~15 minutes via WorkManager, even when the app is closed, and posts an alert on new installs/sales/reviews.
/// </summary>
// Fixed Java name: WorkManager persists the class name, so it must not change between builds.
[Register("com.ooeco.partnerpulse.MetricsWorker")]
public sealed class MetricsWorker : Worker
{
    private const string UniqueName = "partnerpulse-metrics";

    public MetricsWorker(Context context, WorkerParameters workerParams) : base(context, workerParams)
    {
    }

    public override Result DoWork()
    {
        var state = IPlatformApplication.Current?.Services.GetService<MobileAppState>();
        if (state == null) return Result.InvokeRetry();

        try
        {
            state.RunBackgroundCheckAsync().GetAwaiter().GetResult();
            return Result.InvokeSuccess();
        }
        catch
        {
            return Result.InvokeRetry();
        }
    }

    public static void Schedule()
    {
        var constraints = new Constraints.Builder()
            .SetRequiredNetworkType(NetworkType.Connected!)
            .Build();

        // 15 minutes is the shortest period WorkManager allows.
        var request = new PeriodicWorkRequest.Builder(Java.Lang.Class.FromType(typeof(MetricsWorker)), 15, Java.Util.Concurrent.TimeUnit.Minutes!)
            .SetConstraints(constraints)
            .Build();

        WorkManager.GetInstance(Android.App.Application.Context)
            .EnqueueUniquePeriodicWork(UniqueName, ExistingPeriodicWorkPolicy.Keep!, (PeriodicWorkRequest)request);
    }

    public static void Cancel()
        => WorkManager.GetInstance(Android.App.Application.Context).CancelUniqueWork(UniqueName);
}
