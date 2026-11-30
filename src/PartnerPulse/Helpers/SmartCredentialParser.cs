using System.Text.Json;
using System.Text.RegularExpressions;
using PartnerPulse.Services;

namespace PartnerPulse.Helpers;

public sealed record ParsedCredentialBundle(
    bool Success,
    string TenantId,
    string ClientId,
    string ClientSecret,
    string ProductIds);

/// <summary>
/// Extracts Entra ID credentials from clipboard JSON or key-value text, validates GUIDs,
/// and translates technical AADSTS errors into clear user guidance.
/// </summary>
public static class SmartCredentialParser
{
    private static readonly Regex GuidRegex = new(
        @"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$",
        RegexOptions.Compiled);

    public static bool IsValidGuid(string? value)
        => !string.IsNullOrWhiteSpace(value) && GuidRegex.IsMatch(value.Trim());

    public static ParsedCredentialBundle TryParse(string? rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return new ParsedCredentialBundle(false, string.Empty, string.Empty, string.Empty, string.Empty);
        }

        var trimmed = rawText.Trim();
        if (trimmed.StartsWith('{'))
        {
            var jsonParsed = TryParseJson(trimmed);
            if (jsonParsed.Success) return jsonParsed;
        }

        return TryParseKeyValueLines(trimmed);
    }

    public static string FormatFriendlyAuthError(string rawError, AppLanguage lang)
    {
        if (string.IsNullOrWhiteSpace(rawError))
        {
            return rawError;
        }

        var lower = rawError.ToLowerInvariant();
        bool isTr = lang == AppLanguage.Tr;

        if (lower.Contains("aadsts7000215") || lower.Contains("invalid client secret"))
        {
            return isTr
                ? "Client Secret hatalı veya süresi dolmuş (AADSTS7000215). Partner Center / Entra ID'de Secret Değerini (Value) kopyaladığınızdan emin olun; Secret ID değil."
                : "Client Secret is invalid or expired (AADSTS7000215). Copy the Secret Value (not the Secret ID) from Partner Center / Entra ID.";
        }

        if (lower.Contains("aadsts700016") || lower.Contains("application with identifier"))
        {
            return isTr
                ? "Client ID (Uygulama Kimliği) bu dizinde bulunamadı (AADSTS700016). Client ID ve Tenant ID'nin aynı Entra ID hesabına ait olduğunu kontrol edin."
                : "Client ID was not found in this directory (AADSTS700016). Verify that Client ID and Tenant ID belong to the same Entra ID tenant.";
        }

        if (lower.Contains("aadsts90002") || lower.Contains("tenant") && lower.Contains("not found"))
        {
            return isTr
                ? "Tenant ID (Dizin Kimliği) geçersiz veya bulunamadı (AADSTS90002). Partner Center > Account settings altındaki Tenant ID GUID değerini kontrol edin."
                : "Tenant ID is invalid or not found (AADSTS90002). Verify the Tenant ID GUID under Partner Center > Account settings.";
        }

        if (lower.Contains("403") || lower.Contains("forbidden") || lower.Contains("unauthorized"))
        {
            return isTr
                ? "Kimlik doğrulandı ancak erişim reddedildi (403). Partner Center > User management > Microsoft Entra applications bölümünden bu uygulamaya 'Manager' rolü verildiğinden emin olun."
                : "Authenticated, but access was denied (403). Ensure this app is assigned the 'Manager' role in Partner Center > User management > Microsoft Entra applications.";
        }

        return rawError;
    }

    private static ParsedCredentialBundle TryParseJson(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new ParsedCredentialBundle(false, string.Empty, string.Empty, string.Empty, string.Empty);
            }

            var tenant = FindJsonField(doc.RootElement, "tenantId", "tenant_id", "tenant", "directoryId");
            var client = FindJsonField(doc.RootElement, "clientId", "client_id", "appId", "applicationId");
            var secret = FindJsonField(doc.RootElement, "clientSecret", "client_secret", "secret", "password", "value");
            var products = FindJsonField(doc.RootElement, "productIds", "productId", "storeId", "manualProductIds");

            bool ok = !string.IsNullOrWhiteSpace(tenant) || !string.IsNullOrWhiteSpace(client) || !string.IsNullOrWhiteSpace(secret);
            return new ParsedCredentialBundle(ok, tenant, client, secret, products);
        }
        catch
        {
            return new ParsedCredentialBundle(false, string.Empty, string.Empty, string.Empty, string.Empty);
        }
    }

    private static ParsedCredentialBundle TryParseKeyValueLines(string text)
    {
        string tenant = string.Empty;
        string client = string.Empty;
        string secret = string.Empty;
        string products = string.Empty;

        var lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var line in lines)
        {
            int sep = line.IndexOf('=');
            int colon = line.IndexOf(':');
            if (sep < 0 || (colon >= 0 && colon < sep)) sep = colon;
            if (sep <= 0 || sep >= line.Length - 1) continue;

            var key = line[..sep].Trim().ToLowerInvariant().Replace(" ", "").Replace("_", "").Replace("-", "");
            var val = line[(sep + 1)..].Trim().Trim('"', '\'');

            if (key is "tenantid" or "tenant" or "directoryid" or "dizinkimligi")
            {
                tenant = val;
            }
            else if (key is "clientid" or "appid" or "applicationid" or "uygulamakimligi")
            {
                client = val;
            }
            else if (key is "clientsecret" or "secret" or "secretvalue" or "password")
            {
                secret = val;
            }
            else if (key is "productid" or "productids" or "storeid" or "manualproductids")
            {
                products = val;
            }
        }

        bool ok = !string.IsNullOrWhiteSpace(tenant) || !string.IsNullOrWhiteSpace(client) || !string.IsNullOrWhiteSpace(secret);
        return new ParsedCredentialBundle(ok, tenant, client, secret, products);
    }

    private static string FindJsonField(JsonElement obj, params string[] names)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            foreach (var candidate in names)
            {
                if (prop.Name.Equals(candidate, StringComparison.OrdinalIgnoreCase) && prop.Value.ValueKind == JsonValueKind.String)
                {
                    return prop.Value.GetString()?.Trim() ?? string.Empty;
                }
            }
        }
        return string.Empty;
    }
}
