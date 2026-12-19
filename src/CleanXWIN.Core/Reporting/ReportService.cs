namespace CleanXWIN.Core.Reporting;

using System.Globalization;
using System.Net;
using System.Text;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using CleanXWIN.Shared;

/// <summary>
/// Builds reports from persisted operation records only. Failed and skipped operations are
/// always reported separately and are never added to the recovered byte total.
/// </summary>
public sealed class ReportService : IReportService
{
    private readonly ICleanupHistoryStore _cleanupHistory;
    private readonly IScanHistoryStore _scanHistory;
    private readonly IAppDataStore _appData;
    private readonly IClock _clock;

    public ReportService(ICleanupHistoryStore cleanupHistory, IScanHistoryStore scanHistory, IAppDataStore appData, IClock clock)
    {
        _cleanupHistory = cleanupHistory ?? throw new ArgumentNullException(nameof(cleanupHistory));
        _scanHistory = scanHistory ?? throw new ArgumentNullException(nameof(scanHistory));
        _appData = appData ?? throw new ArgumentNullException(nameof(appData));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <inheritdoc />
    public async Task<ReportDocument> BuildCleanupReportAsync(string? sessionId, CancellationToken cancellationToken = default)
    {
        var sessions = await _cleanupHistory.GetRecentCleanupsAsync(50, cancellationToken).ConfigureAwait(false);
        var session = sessionId is null
            ? sessions.FirstOrDefault()
            : sessions.FirstOrDefault(s => s.SessionId == sessionId);

        var document = new ReportDocument
        {
            Title = "Cleanup report",
            Kind = "Cleanup",
            GeneratedUtc = _clock.UtcNow,
        };

        if (session is null)
        {
            document.Summary = "No cleanup has been recorded yet.";
            document.Notes.Add("Run a cleanup from the Smart Cleaner page to populate this report.");
            return document;
        }

        document.Summary = string.Format(
            CultureInfo.InvariantCulture,
            "Cleanup {0} finished {1:u}. Recovered {2} across {3} operation(s). {4} failed and {5} were skipped.",
            session.SessionId[..Math.Min(8, session.SessionId.Length)],
            session.CompletedUtc,
            Humanize.Bytes(session.RecoveredBytes),
            session.Succeeded,
            session.Failed,
            session.Skipped);

        if (session.RecoveredBytes == 0)
        {
            document.Summary += " No storage was recovered.";
        }

        document.Rows.Add(new ReportRow
        {
            Category = "Recovered",
            Description = "Successfully quarantined",
            Bytes = session.RecoveredBytes,
            Count = session.Succeeded,
            Outcome = "Success",
        });

        document.Rows.Add(new ReportRow
        {
            Category = "Failed",
            Description = "Operations that did not complete",
            Bytes = session.FailedBytes,
            Count = session.Failed,
            Outcome = "Failed",
        });

        document.Rows.Add(new ReportRow
        {
            Category = "Skipped",
            Description = "Blocked by the safety engine or in use",
            Bytes = session.SkippedBytes,
            Count = session.Skipped,
            Outcome = "Skipped",
        });

        document.Notes.Add($"Mode: {session.Mode}");
        document.Notes.Add($"Trigger: {session.Trigger}");
        document.Notes.Add("Recovered bytes exclude failed and skipped items by design.");
        return document;
    }

    /// <inheritdoc />
    public async Task<ReportDocument> BuildScanReportAsync(string? sessionId, CancellationToken cancellationToken = default)
    {
        var sessions = await _scanHistory.GetRecentScansAsync(50, cancellationToken).ConfigureAwait(false);
        var session = sessionId is null ? sessions.FirstOrDefault() : sessions.FirstOrDefault(s => s.SessionId == sessionId);

        var document = new ReportDocument
        {
            Title = "Scan report",
            Kind = "Scan",
            GeneratedUtc = _clock.UtcNow,
        };

        if (session is null)
        {
            document.Summary = "No scan has been recorded yet.";
            document.Notes.Add("Run a Smart Scan to populate this report.");
            return document;
        }

        document.Summary = string.Format(
            CultureInfo.InvariantCulture,
            "Scan {0} completed {1:u} in {2}. Detected {3} across {4:N0} file(s); {5:N0} item(s) were skipped.",
            session.SessionId[..Math.Min(8, session.SessionId.Length)],
            session.CompletedUtc,
            Humanize.Duration(session.CompletedUtc - session.StartedUtc),
            Humanize.Bytes(session.TotalBytes),
            session.TotalFiles,
            session.TotalSkipped);

        foreach (var part in session.CategorySummary.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var pieces = part.Split('|');
            document.Rows.Add(new ReportRow
            {
                Category = pieces.Length > 0 ? pieces[0] : "Unknown",
                Description = pieces.Length > 1 ? pieces[1] : string.Empty,
                Bytes = pieces.Length > 2 && long.TryParse(pieces[2], out var bytes) ? bytes : 0,
                Count = pieces.Length > 3 && int.TryParse(pieces[3], out var count) ? count : 0,
                Outcome = "Detected",
            });
        }

        if (session.ErrorCount > 0)
        {
            document.Notes.Add($"{session.ErrorCount} error(s) were recorded during the scan.");
        }

        return document;
    }

    /// <inheritdoc />
    public async Task<ReportFile> ExportAsync(ReportDocument document, string format, string destinationDirectory, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);

        var normalized = (format ?? "html").Trim().ToLowerInvariant();
        if (normalized is not ("html" or "csv"))
        {
            throw new ArgumentException("Only 'html' and 'csv' exports are supported.", nameof(format));
        }

        if (string.IsNullOrWhiteSpace(destinationDirectory))
        {
            throw new ArgumentException("A destination directory is required.", nameof(destinationDirectory));
        }

        Directory.CreateDirectory(destinationDirectory);

        var stamp = _clock.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var fileName = $"CleanXWIN-{document.Kind}-{stamp}.{normalized}";
        var path = Path.Combine(destinationDirectory, fileName);

        var content = normalized == "csv" ? BuildCsv(document) : BuildHtml(document);
        await File.WriteAllTextAsync(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken).ConfigureAwait(false);

        var info = new FileInfo(path);
        await _appData.SaveReportAsync(new ReportRecord
        {
            Kind = document.Kind,
            Title = document.Title,
            FilePath = path,
            Format = normalized.ToUpperInvariant(),
            SizeBytes = info.Length,
            CreatedUtc = _clock.UtcNow,
        }, cancellationToken).ConfigureAwait(false);

        return new ReportFile { FilePath = path, Format = normalized.ToUpperInvariant(), SizeBytes = info.Length };
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ReportRecord>> GetHistoryAsync(int count, CancellationToken cancellationToken = default) =>
        _appData.GetReportsAsync(count, cancellationToken);

    private static string BuildCsv(ReportDocument document)
    {
        var builder = new StringBuilder();
        builder.AppendLine("title,kind,generated_utc,summary");
        builder.AppendLine(string.Join(',', Quote(document.Title), Quote(document.Kind), Quote(document.GeneratedUtc.ToString("O", CultureInfo.InvariantCulture)), Quote(document.Summary)));

        builder.AppendLine();
        builder.AppendLine("category,description,bytes,count,outcome");
        foreach (var row in document.Rows)
        {
            builder.AppendLine(string.Join(',',
                Quote(row.Category),
                Quote(row.Description),
                row.Bytes.ToString(CultureInfo.InvariantCulture),
                row.Count.ToString(CultureInfo.InvariantCulture),
                Quote(row.Outcome)));
        }

        if (document.Notes.Count > 0)
        {
            builder.AppendLine();
            builder.AppendLine("notes");
            foreach (var note in document.Notes)
            {
                builder.AppendLine(Quote(note));
            }
        }

        return builder.ToString();
    }

    private static string BuildHtml(ReportDocument document)
    {
        var builder = new StringBuilder();
        builder.AppendLine("<!DOCTYPE html>");
        builder.AppendLine("<html lang=\"en\"><head><meta charset=\"utf-8\" />");
        builder.AppendLine($"<title>{WebUtility.HtmlEncode(document.Title)}</title>");
        builder.AppendLine("<style>");
        builder.AppendLine("body{background:#0B1120;color:#F8FAFC;font-family:'Segoe UI',sans-serif;margin:0;padding:32px;}");
        builder.AppendLine("h1{font-size:26px;margin:0 0 8px;}h2{font-size:18px;margin:28px 0 10px;color:#22D3EE;}");
        builder.AppendLine("p{color:#94A3B8;line-height:1.6;}table{width:100%;border-collapse:collapse;margin-top:12px;}");
        builder.AppendLine("th{text-align:left;color:#94A3B8;font-weight:600;font-size:12px;text-transform:uppercase;letter-spacing:.06em;padding:10px 12px;border-bottom:1px solid #29394D;}");
        builder.AppendLine("td{padding:10px 12px;border-bottom:1px solid #1D2A3D;font-size:14px;}");
        builder.AppendLine(".card{background:#172235;border:1px solid #29394D;border-radius:14px;padding:20px 24px;}");
        builder.AppendLine(".badge{display:inline-block;padding:2px 10px;border-radius:999px;background:#1D2A3D;color:#22D3EE;font-size:12px;}");
        builder.AppendLine("li{color:#94A3B8;margin:6px 0;}");
        builder.AppendLine("</style></head><body>");
        builder.AppendLine("<div class=\"card\">");
        builder.AppendLine($"<h1>{WebUtility.HtmlEncode(document.Title)}</h1>");
        builder.AppendLine($"<span class=\"badge\">{WebUtility.HtmlEncode(document.Kind)}</span>");
        builder.AppendLine($"<p>{WebUtility.HtmlEncode(document.Summary)}</p>");
        builder.AppendLine($"<p>Generated {document.GeneratedUtc:u} by CleanX WIN</p>");
        builder.AppendLine("</div>");

        builder.AppendLine("<h2>Breakdown</h2>");
        builder.AppendLine("<table><thead><tr><th>Category</th><th>Description</th><th>Size</th><th>Count</th><th>Outcome</th></tr></thead><tbody>");
        foreach (var row in document.Rows)
        {
            builder.AppendLine("<tr>");
            builder.AppendLine($"<td>{WebUtility.HtmlEncode(row.Category)}</td>");
            builder.AppendLine($"<td>{WebUtility.HtmlEncode(row.Description)}</td>");
            builder.AppendLine($"<td>{WebUtility.HtmlEncode(Humanize.Bytes(row.Bytes))}</td>");
            builder.AppendLine($"<td>{row.Count.ToString("N0", CultureInfo.InvariantCulture)}</td>");
            builder.AppendLine($"<td>{WebUtility.HtmlEncode(row.Outcome)}</td>");
            builder.AppendLine("</tr>");
        }

        builder.AppendLine("</tbody></table>");

        if (document.Notes.Count > 0)
        {
            builder.AppendLine("<h2>Notes</h2><ul>");
            foreach (var note in document.Notes)
            {
                builder.AppendLine($"<li>{WebUtility.HtmlEncode(note)}</li>");
            }

            builder.AppendLine("</ul>");
        }

        builder.AppendLine("</body></html>");
        return builder.ToString();
    }

    private static string Quote(string value)
    {
        var safe = value.Replace("\"", "\"\"", StringComparison.Ordinal);
        return "\"" + safe + "\"";
    }
}
