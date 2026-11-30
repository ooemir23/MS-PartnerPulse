using System.Globalization;
using System.IO;
using System.Text;
using PartnerPulse.Models;

namespace PartnerPulse.Services;

/// <summary>
/// Imports exported Partner Center CSV/TSV reports offline without requiring Entra ID credentials.
/// </summary>
public static class CsvReportImporter
{
    public static DashboardSnapshot ImportFile(string filePath)
    {
        var content = File.ReadAllText(filePath, Encoding.UTF8);
        var name = Path.GetFileNameWithoutExtension(filePath);
        return ParseCsv(content, name);
    }

    public static DashboardSnapshot ParseCsv(string csvContent, string reportName = "Imported CSV")
    {
        var lines = csvContent
            .Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .ToList();

        if (lines.Count < 2)
        {
            throw new InvalidOperationException("CSV file must contain a header row and at least one data row.");
        }

        var delimiter = DetectDelimiter(lines[0]);
        var headers = SplitLine(lines[0], delimiter).Select(h => h.Trim().ToLowerInvariant()).ToList();

        int dateCol = FindColumn(headers, "date", "tarih", "day");
        int marketCol = FindColumn(headers, "market", "country", "ülke", "region");
        int typeCol = FindColumn(headers, "acquisitiontype", "acquisition type", "type", "tür");
        int clientCol = FindColumn(headers, "storeclient", "store client", "source", "channel", "kaynak");
        int addOnCol = FindColumn(headers, "inappproductname", "inappproductid", "add-on", "addon", "product", "eklenti");
        int qtyCol = FindColumn(headers, "acquisitionquantity", "orderquantity", "installs", "acquisitions", "quantity", "qty", "count", "adet", "indirme");
        int revCol = FindColumn(headers, "purchasepriceusdamount", "revenueusd", "revenue", "priceusd", "usd", "gelir", "amount");

        var acqRows = new List<AppAcquisitionRow>();
        var inAppRows = new List<InAppAcquisitionRow>();

        bool looksLikeAddOnReport = addOnCol >= 0 || revCol >= 0;

        for (int i = 1; i < lines.Count; i++)
        {
            var cols = SplitLine(lines[i], delimiter);
            var date = dateCol >= 0 && dateCol < cols.Count ? ParseFlexibleDate(cols[dateCol]) : DateOnly.FromDateTime(DateTime.Today);
            var qty = qtyCol >= 0 && qtyCol < cols.Count ? ParseFlexibleInt(cols[qtyCol]) : 1;
            var rev = revCol >= 0 && revCol < cols.Count ? ParseFlexibleDecimal(cols[revCol]) : 0m;
            var market = marketCol >= 0 && marketCol < cols.Count && !string.IsNullOrWhiteSpace(cols[marketCol]) ? cols[marketCol].Trim() : "Unknown";
            var acqType = typeCol >= 0 && typeCol < cols.Count && !string.IsNullOrWhiteSpace(cols[typeCol]) ? cols[typeCol].Trim() : (rev > 0 ? "Paid" : "Free");
            var client = clientCol >= 0 && clientCol < cols.Count && !string.IsNullOrWhiteSpace(cols[clientCol]) ? cols[clientCol].Trim() : "Microsoft Store";
            var addOn = addOnCol >= 0 && addOnCol < cols.Count ? cols[addOnCol].Trim() : string.Empty;

            if (looksLikeAddOnReport && (!string.IsNullOrWhiteSpace(addOn) || rev > 0))
            {
                inAppRows.Add(new InAppAcquisitionRow
                {
                    Date = date,
                    AddOnId = string.IsNullOrWhiteSpace(addOn) ? "add-on" : addOn,
                    AddOnName = string.IsNullOrWhiteSpace(addOn) ? "Add-on" : addOn,
                    AcquisitionType = acqType,
                    Quantity = qty,
                    RevenueUsd = rev
                });
            }
            else
            {
                acqRows.Add(new AppAcquisitionRow
                {
                    Date = date,
                    Market = market,
                    AcquisitionType = acqType,
                    StoreClient = client,
                    Quantity = qty
                });
            }
        }

        var allDates = acqRows.Select(r => r.Date).Concat(inAppRows.Select(r => r.Date)).Where(d => d != default).ToList();
        var startDate = allDates.Count > 0 ? allDates.Min() : DateOnly.FromDateTime(DateTime.Today.AddDays(-29));
        var endDate = allDates.Count > 0 ? allDates.Max() : DateOnly.FromDateTime(DateTime.Today);
        var rangeDays = Math.Max(1, endDate.DayNumber - startDate.DayNumber + 1);

        return PartnerCenterApiClient.BuildSnapshot(
            "CSV",
            reportName,
            rangeDays,
            startDate,
            endDate,
            "CSV Import",
            acqRows,
            inAppRows,
            Array.Empty<ReviewItem>(),
            0,
            $"Imported {lines.Count - 1} rows from CSV.");
    }

    private static char DetectDelimiter(string headerLine)
    {
        int commas = headerLine.Count(c => c == ',');
        int semis = headerLine.Count(c => c == ';');
        int tabs = headerLine.Count(c => c == '\t');
        if (tabs > commas && tabs > semis) return '\t';
        return semis > commas ? ';' : ',';
    }

    private static List<string> SplitLine(string line, char delimiter)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    sb.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == delimiter && !inQuotes)
            {
                result.Add(sb.ToString());
                sb.Clear();
            }
            else
            {
                sb.Append(c);
            }
        }

        result.Add(sb.ToString());
        return result;
    }

    private static int FindColumn(IReadOnlyList<string> headers, params string[] candidates)
    {
        foreach (var candidate in candidates)
        {
            for (int i = 0; i < headers.Count; i++)
            {
                if (headers[i].Equals(candidate, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
        }

        foreach (var candidate in candidates)
        {
            for (int i = 0; i < headers.Count; i++)
            {
                if (headers[i].Contains(candidate, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
        }

        return -1;
    }

    private static DateOnly ParseFlexibleDate(string raw)
    {
        var trimmed = raw.Trim();
        if (DateOnly.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        if (DateOnly.TryParse(trimmed, CultureInfo.CurrentCulture, DateTimeStyles.None, out var dc)) return dc;
        if (DateTimeOffset.TryParse(trimmed, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto)) return DateOnly.FromDateTime(dto.Date);
        return DateOnly.FromDateTime(DateTime.Today);
    }

    private static int ParseFlexibleInt(string raw)
    {
        var cleaned = raw.Trim();
        return int.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out var i) ? i : 0;
    }

    private static decimal ParseFlexibleDecimal(string raw)
    {
        var cleaned = raw.Trim().Replace("$", "").Replace("€", "").Replace("₺", "");
        if (decimal.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out var d)) return d;
        if (decimal.TryParse(cleaned, NumberStyles.Any, new CultureInfo("tr-TR"), out var dtr)) return dtr;
        return 0m;
    }
}
