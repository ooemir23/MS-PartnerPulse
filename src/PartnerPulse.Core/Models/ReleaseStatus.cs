using System.Text.Json;

namespace PartnerPulse.Models;

/// <summary>Microsoft Store submission state of one app (from the Submission API).</summary>
public sealed class ReleaseStatus
{
    public string ProductId { get; set; } = string.Empty;

    /// <summary>Raw API status of the pending submission, or "Published" when nothing is pending.</summary>
    public string Status { get; set; } = string.Empty;
    public bool HasPending { get; set; }
    public string PendingVersion { get; set; } = string.Empty;
    public string LiveVersion { get; set; } = string.Empty;
    public IReadOnlyList<string> Errors { get; set; } = Array.Empty<string>();

    public bool IsFailed => Status.Contains("Failed", StringComparison.OrdinalIgnoreCase);

    /// <summary>Stable key into <c>LocalizationService</c> (ReleaseState*).</summary>
    public string StateKey => Status switch
    {
        "Published" => "ReleaseStatePublished",
        "Certification" or "PreProcessing" or "CommitStarted" or "PendingCommit" or "CommitFailed" when !IsFailed
            => "ReleaseStateCertification",
        "Release" or "Publishing" => "ReleaseStatePublishing",
        "PendingPublication" => "ReleaseStatePublishing",
        _ when IsFailed => "ReleaseStateFailed",
        _ => "ReleaseStateInProgress"
    };
}

public static class ReleaseStatusParser
{
    /// <summary>Reads GET /my/applications/{id}: ids of the pending and last published submissions.</summary>
    public static (string? PendingId, string? PublishedId) ParseApplication(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return (SubmissionId(doc.RootElement, "pendingApplicationSubmission"),
                SubmissionId(doc.RootElement, "lastPublishedApplicationSubmission"));
    }

    /// <summary>Reads GET /my/applications/{id}/submissions/{sid}/status.</summary>
    public static (string Status, IReadOnlyList<string> Errors) ParseStatus(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var status = root.TryGetProperty("status", out var s) ? s.GetString() ?? string.Empty : string.Empty;

        var errors = new List<string>();
        if (root.TryGetProperty("statusDetails", out var details)
            && details.TryGetProperty("errors", out var errs) && errs.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in errs.EnumerateArray())
            {
                if (e.TryGetProperty("details", out var d) && d.GetString() is { Length: > 0 } text) errors.Add(text);
            }
        }
        return (status, errors);
    }

    /// <summary>Highest package version in GET /my/applications/{id}/submissions/{sid}.</summary>
    public static string ParseVersion(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("applicationPackages", out var pkgs) || pkgs.ValueKind != JsonValueKind.Array)
            return string.Empty;

        Version? best = null;
        foreach (var p in pkgs.EnumerateArray())
        {
            if (p.TryGetProperty("version", out var v) && Version.TryParse(v.GetString(), out var ver) && (best == null || ver > best))
                best = ver;
        }
        return best?.ToString() ?? string.Empty;
    }

    private static string? SubmissionId(JsonElement root, string name)
        => root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Object
           && el.TryGetProperty("id", out var id) ? id.GetString() : null;
}
