using System.Text.Json;

namespace PartnerPulse.Helpers;

/// <summary>Android companion app distribution via GitHub Releases (public repo).</summary>
public static class AppLinks
{
    private const string Repo = "ooemir23/MS-PartnerPulse";
    public const string ApkAssetName = "PartnerPulse-android.apk";

    public const string ReleasesPageUrl = $"https://github.com/{Repo}/releases/latest";
    public const string ApkDownloadUrl = $"https://github.com/{Repo}/releases/latest/download/{ApkAssetName}";
    public const string LatestReleaseApiUrl = $"https://api.github.com/repos/{Repo}/releases/latest";

    /// <summary>Only APKs served from this repo's releases are accepted.</summary>
    public const string TrustedDownloadPrefix = $"https://github.com/{Repo}/releases/download/";
}

public sealed record AppUpdateInfo(Version Version, string ApkUrl, string? Sha256Hex);

public static class AppUpdateParser
{
    /// <summary>
    /// Parses the GitHub "latest release" JSON. Returns null unless the release is newer than <paramref name="current"/>
    /// and has the expected APK asset hosted on the trusted repo.
    /// </summary>
    public static AppUpdateInfo? ParseLatestRelease(string json, Version current)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) return null;
        if (root.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True) return null;

        var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? string.Empty : string.Empty;
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var version)) return null;
        if (Normalize(version) <= Normalize(current)) return null;

        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        foreach (var asset in assets.EnumerateArray())
        {
            var name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
            if (!string.Equals(name, AppLinks.ApkAssetName, StringComparison.OrdinalIgnoreCase)) continue;

            var url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() ?? string.Empty : string.Empty;
            if (!url.StartsWith(AppLinks.TrustedDownloadPrefix, StringComparison.Ordinal)) return null;

            // GitHub exposes "digest": "sha256:<hex>" on release assets.
            string? sha = null;
            if (asset.TryGetProperty("digest", out var dg) && dg.GetString() is { } digest
                && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                sha = digest[7..].ToLowerInvariant();
            }
            return new AppUpdateInfo(version, url, sha);
        }
        return null;
    }

    // "1.0.2" and "1.0.2.0" must compare equal.
    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
}
