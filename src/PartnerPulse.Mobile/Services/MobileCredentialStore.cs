using System.Text.Json;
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
        var json = JsonSerializer.Serialize(creds);
        await SecureStorage.Default.SetAsync(KeyCredentials, json);
    }

    public async Task<PartnerCredentials?> LoadCredentialsAsync()
    {
        try
        {
            var json = await SecureStorage.Default.GetAsync(KeyCredentials);
            if (string.IsNullOrWhiteSpace(json)) return null;
            return JsonSerializer.Deserialize<PartnerCredentials>(json);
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

    public (int Acquisitions, int AddOnQty, int Reviews)? LoadLastMetrics(string productId, int rangeDays)
    {
        var key = $"partnerpulse.baseline.{productId}.{rangeDays}";
        var raw = Preferences.Default.Get(key, string.Empty);
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var parts = raw.Split('|');
        if (parts.Length == 3
            && int.TryParse(parts[0], out var acq)
            && int.TryParse(parts[1], out var addOn)
            && int.TryParse(parts[2], out var rev))
        {
            return (acq, addOn, rev);
        }
        return null;
    }

    public void SaveLastMetrics(string productId, int rangeDays, int acquisitions, int addOnQty, int reviews)
    {
        var key = $"partnerpulse.baseline.{productId}.{rangeDays}";
        Preferences.Default.Set(key, $"{acquisitions}|{addOnQty}|{reviews}");
    }

    public void SaveSnapshotCache(DashboardSnapshot snapshot)
    {
        try
        {
            var json = JsonSerializer.Serialize(snapshot);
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
            return JsonSerializer.Deserialize<DashboardSnapshot>(json);
        }
        catch
        {
            return null;
        }
    }
}
