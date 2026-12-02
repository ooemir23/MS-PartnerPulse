using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PartnerPulse.Models;

namespace PartnerPulse.Helpers;

/// <summary>
/// Encodes and decodes Partner Center credentials into a compact, checksummed transfer code (PP1.&lt;payload&gt;)
/// so users can move their Tenant ID, Client ID, Client Secret, and Store IDs from Desktop to Mobile in one paste.
/// </summary>
public static class CredentialTransferCodec
{
    private const string Prefix = "PP1.";

    private sealed class TransferPayload
    {
        [JsonPropertyName("t")]
        public string TenantId { get; set; } = string.Empty;

        [JsonPropertyName("c")]
        public string ClientId { get; set; } = string.Empty;

        [JsonPropertyName("s")]
        public string ClientSecret { get; set; } = string.Empty;

        [JsonPropertyName("m")]
        public string ManualProductIds { get; set; } = string.Empty;
    }

    public static string Encode(PartnerCredentials credentials)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        if (!credentials.IsValid())
        {
            throw new InvalidOperationException("Credentials must include TenantId, ClientId, and ClientSecret.");
        }

        var payload = new TransferPayload
        {
            TenantId = credentials.TenantId.Trim(),
            ClientId = credentials.ClientId.Trim(),
            ClientSecret = credentials.ClientSecret.Trim(),
            ManualProductIds = (credentials.ManualProductIds ?? string.Empty).Trim()
        };

        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(payload);
        byte[] compressed;
        using (var ms = new MemoryStream())
        {
            using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            {
                gz.Write(jsonBytes, 0, jsonBytes.Length);
            }
            compressed = ms.ToArray();
        }

        var checksum = SHA256.HashData(compressed);
        var combined = new byte[compressed.Length + 4];
        Buffer.BlockCopy(compressed, 0, combined, 0, compressed.Length);
        Buffer.BlockCopy(checksum, 0, combined, compressed.Length, 4);

        return Prefix + ToBase64Url(combined);
    }

    /// <param name="error">On failure, a <see cref="PartnerPulse.Services.LocalizationService"/> key (TransferErr*).</param>
    public static bool TryDecode(string? rawCode, out PartnerCredentials credentials, out string error)
    {
        credentials = new PartnerCredentials();
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(rawCode))
        {
            error = "TransferErrEmpty";
            return false;
        }

        var normalized = new string(rawCode.Where(c => !char.IsWhiteSpace(c)).ToArray());
        if (!normalized.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            error = "TransferErrPrefix";
            return false;
        }

        byte[] combined;
        try
        {
            combined = FromBase64Url(normalized[Prefix.Length..]);
        }
        catch
        {
            error = "TransferErrCorrupt";
            return false;
        }

        if (combined.Length <= 4)
        {
            error = "TransferErrShort";
            return false;
        }

        var compressedLen = combined.Length - 4;
        var compressed = new byte[compressedLen];
        Buffer.BlockCopy(combined, 0, compressed, 0, compressedLen);

        var expectedHash = SHA256.HashData(compressed);
        for (int i = 0; i < 4; i++)
        {
            if (combined[compressedLen + i] != expectedHash[i])
            {
                error = "TransferErrChecksum";
                return false;
            }
        }

        try
        {
            using var input = new MemoryStream(compressed);
            using var gz = new GZipStream(input, CompressionMode.Decompress);
            var payload = JsonSerializer.Deserialize<TransferPayload>(gz);
            if (payload is null)
            {
                error = "TransferErrUnreadable";
                return false;
            }

            credentials = new PartnerCredentials
            {
                TenantId = payload.TenantId?.Trim() ?? string.Empty,
                ClientId = payload.ClientId?.Trim() ?? string.Empty,
                ClientSecret = payload.ClientSecret?.Trim() ?? string.Empty,
                ManualProductIds = payload.ManualProductIds?.Trim() ?? string.Empty
            };

            if (!credentials.IsValid())
            {
                error = "TransferErrMissingFields";
                return false;
            }

            return true;
        }
        catch
        {
            error = "TransferErrDecode";
            return false;
        }
    }

    private static string ToBase64Url(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromBase64Url(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4)
        {
            case 2: padded += "=="; break;
            case 3: padded += "="; break;
        }
        return Convert.FromBase64String(padded);
    }
}
