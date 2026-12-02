using Android.Gms.Tasks;
using Xamarin.Google.MLKit.Vision.Barcode.Common;
using Xamarin.Google.MLKit.Vision.CodeScanner;

namespace PartnerPulse.Mobile;

/// <summary>
/// Google Play services code scanner: Google shows the camera UI, so the app needs no CAMERA permission.
/// Returns null when the user cancels.
/// </summary>
public static class QrScanner
{
    public static Task<string?> ScanAsync()
    {
        var activity = Platform.CurrentActivity ?? throw new InvalidOperationException("No activity.");
        var options = new GmsBarcodeScannerOptions.Builder()
            .SetBarcodeFormats(Barcode.FormatQrCode)
            .Build();

        var tcs = new TaskCompletionSource<string?>();
        var listener = new Listener(tcs);
        GmsBarcodeScanning.GetClient(activity, options)
            .StartScan()
            .AddOnSuccessListener(listener)
            .AddOnCanceledListener(listener)
            .AddOnFailureListener(listener);
        return tcs.Task;
    }

    private sealed class Listener(TaskCompletionSource<string?> tcs)
        : Java.Lang.Object, IOnSuccessListener, IOnCanceledListener, IOnFailureListener
    {
        public void OnSuccess(Java.Lang.Object? result) => tcs.TrySetResult((result as Barcode)?.RawValue);
        public void OnCanceled() => tcs.TrySetResult(null);
        public void OnFailure(Java.Lang.Exception e) => tcs.TrySetException(e);
    }
}
