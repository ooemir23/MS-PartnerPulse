using System.Security.Cryptography;
using PartnerPulse.Helpers;

namespace PartnerPulse.Mobile.Services;

/// <summary>
/// Checks GitHub Releases for a newer APK, downloads it, verifies its SHA-256 and hands it to the Android installer.
/// Android still asks the user to confirm and rejects APKs not signed with the same key.
/// </summary>
public sealed class AppUpdateService
{
    private static readonly HttpClient Http = CreateClient();

    public static Version CurrentVersion => AppInfo.Current.Version;

    public async Task<AppUpdateInfo?> CheckAsync(CancellationToken ct = default)
    {
        var json = await Http.GetStringAsync(AppLinks.LatestReleaseApiUrl, ct);
        return AppUpdateParser.ParseLatestRelease(json, CurrentVersion);
    }

    public async Task DownloadAndInstallAsync(AppUpdateInfo update, CancellationToken ct = default)
    {
        var path = Path.Combine(FileSystem.CacheDirectory, AppLinks.ApkAssetName);
        await using (var source = await Http.GetStreamAsync(update.ApkUrl, ct))
        await using (var file = File.Create(path))
        {
            await source.CopyToAsync(file, ct);
        }

        if (update.Sha256Hex != null)
        {
            await using var check = File.OpenRead(path);
            var actual = Convert.ToHexString(await SHA256.HashDataAsync(check, ct)).ToLowerInvariant();
            if (actual != update.Sha256Hex)
            {
                File.Delete(path);
                throw new InvalidDataException("APK checksum mismatch.");
            }
        }

        // Essentials' FileProvider grants the installer read access to the file.
        await Launcher.Default.OpenAsync(new OpenFileRequest
        {
            File = new ReadOnlyFile(path, "application/vnd.android.package-archive")
        });
    }

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PartnerPulse-Android"); // GitHub API requires a User-Agent
        return http;
    }
}
