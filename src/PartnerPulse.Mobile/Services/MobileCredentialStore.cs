using System.Text.Json;
using PartnerPulse.Helpers;
using PartnerPulse.Models;

namespace PartnerPulse.Mobile.Services;

/// <summary>
/// Persists Partner Center credentials in Android Keystore via MAUI SecureStorage
/// and caches non-sensitive preferences/snapshots in AppDataDirectory.
/// </summary>
public sealed class MobileCredentialStore
{
    private const string KeyCredentials = "partnerpulse.credentials.v1";
    private const string KeySupportEmail = "partnerpulse.support_email";
    private const string KeyFavoriteProduct = "partnerpulse.favorite_product";
    private const string KeyThemeDark = "partnerpulse.theme_dark";
    private const string KeyLanguage = "partnerpulse.language";
    private const string KeyNotifications = "partnerpulse.notifications_enabled";

    private static string SnapshotCachePath =>
        Path.Combine(FileSystem.AppDataDirectory, "snapshot_cache.json");

    public async Task SaveCredentialsAsync(PartnerCredentials creds)
    {
        var json = JsonSerializer.Serialize(creds, PartnerPulseJsonContext.Default.PartnerCredentials);
        await SecureStorage.Default.SetAsync(KeyCredentials, json);
    }

    public async Task<PartnerCredentials?> LoadCredentialsAsync()
    {
        try
        {
            var json = await SecureStorage.Default.GetAsync(KeyCredentials);
            if (string.IsNullOrWhiteSpace(json)) return null;
            return JsonSerializer.Deserialize(json, PartnerPulseJsonContext.Default.PartnerCredentials);
        }
        catch
        {
            return null;
        }
    }

    public void ClearCredentials()
    {
        try
        {
            SecureStorage.Default.Remove(KeyCredentials);
            // Cached snapshot holds the account's business data; drop it together with the credentials.
            if (File.Exists(SnapshotCachePath)) File.Delete(SnapshotCachePath);
        }
        catch
        {
            // Ignore storage errors on clear
        }
    }

    public string LoadSupportEmail() => Preferences.Default.Get(KeySupportEmail, string.Empty);
    public void SaveSupportEmail(string email) => Preferences.Default.Set(KeySupportEmail, (email ?? string.Empty).Trim());

    public string LoadFavoriteProductId() => Preferences.Default.Get(KeyFavoriteProduct, string.Empty);
    public void SaveFavoriteProductId(string id) => Preferences.Default.Set(KeyFavoriteProduct, id ?? string.Empty);

    public bool LoadIsDarkTheme() => Preferences.Default.Get(KeyThemeDark, true);
    public void SaveIsDarkTheme(bool isDark) => Preferences.Default.Set(KeyThemeDark, isDark);

    public string LoadLanguage() => Preferences.Default.Get(KeyLanguage, "tr");
    public void SaveLanguage(string lang) => Preferences.Default.Set(KeyLanguage, lang);

    public bool LoadIsNotificationsEnabled() => Preferences.Default.Get(KeyNotifications, true);
    public void SaveIsNotificationsEnabled(bool enabled) => Preferences.Default.Set(KeyNotifications, enabled);

    // Baseline = what was already counted (per-day totals + seen review ids). Kept in a file: it can exceed Preferences' comfortable size.
    private static string BaselinePath(string productId)
        => Path.Combine(FileSystem.AppDataDirectory, $"baseline_{Uri.EscapeDataString(productId)}.json");

    public MetricBaseline? LoadBaseline(string productId)
    {
        try
        {
            var path = BaselinePath(productId);
            return File.Exists(path) ? JsonSerializer.Deserialize(File.ReadAllText(path), PartnerPulseJsonContext.Default.MetricBaseline) : null;
        }
        catch
        {
            return null;
        }
    }

    public void SaveBaseline(string productId, MetricBaseline baseline)
    {
        try { File.WriteAllText(BaselinePath(productId), JsonSerializer.Serialize(baseline, PartnerPulseJsonContext.Default.MetricBaseline)); }
        catch { /* Non-fatal: next check re-baselines */ }
    }

    public string? LoadLastRelease(string productId) => Preferences.Default.Get($"partnerpulse.release.{productId}", (string?)null);
    public void SaveLastRelease(string productId, string state) => Preferences.Default.Set($"partnerpulse.release.{productId}", state);

    public void SaveSnapshotCache(DashboardSnapshot snapshot)
    {
        try
        {
            var json = JsonSerializer.Serialize(snapshot, PartnerPulseJsonContext.Default.DashboardSnapshot);
            File.WriteAllText(SnapshotCachePath, json);
        }
        catch
        {
            // Non-fatal cache write failure
        }
    }

    public DashboardSnapshot? LoadSnapshotCache()
    {
        try
        {
            if (!File.Exists(SnapshotCachePath)) return null;
            var json = File.ReadAllText(SnapshotCachePath);
            return JsonSerializer.Deserialize(json, PartnerPulseJsonContext.Default.DashboardSnapshot);
        }
        catch
        {
            return null;
        }
    }
}
