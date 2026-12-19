namespace CleanXWIN.Modules.SmartCleaner;

using System.Text;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>
/// Orchestrates Smart Scan and Smart Clean: runs the scanner, persists a truthful session record,
/// executes an approved plan through the quarantine store, and handles the shell-based Recycle Bin
/// category. Nothing here fabricates savings: recovered bytes come from verified operations only.
/// </summary>
public sealed class SmartCleanService
{
    private readonly IScanner _scanner;
    private readonly ICleanupExecutor _executor;
    private readonly IRecycleBinService _recycleBin;
    private readonly IScanHistoryStore _scanHistory;
    private readonly ICleanupHistoryStore _cleanupHistory;
    private readonly IAuditLogger _audit;
    private readonly IClock _clock;

    public SmartCleanService(
        IScanner scanner,
        ICleanupExecutor executor,
        IRecycleBinService recycleBin,
        IScanHistoryStore scanHistory,
        ICleanupHistoryStore cleanupHistory,
        IAuditLogger audit,
        IClock clock)
    {
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
        _executor = executor ?? throw new ArgumentNullException(nameof(executor));
        _recycleBin = recycleBin ?? throw new ArgumentNullException(nameof(recycleBin));
        _scanHistory = scanHistory ?? throw new ArgumentNullException(nameof(scanHistory));
        _cleanupHistory = cleanupHistory ?? throw new ArgumentNullException(nameof(cleanupHistory));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <summary>Runs a scan and records it in history.</summary>
    public async Task<ScanResult> ScanAsync(
        ScanRequest request,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken,
        string trigger = "Manual")
    {
        ArgumentNullException.ThrowIfNull(request);

        var result = await _scanner.ScanAsync(request, progress, cancellationToken).ConfigureAwait(false);

        try
        {
            var summary = BuildCategorySummary(result);
            await _scanHistory.SaveScanAsync(new ScanSessionRecord
            {
                SessionId = result.SessionId,
                StartedUtc = result.StartedUtc,
                CompletedUtc = result.CompletedUtc,
                TotalBytes = result.TotalBytes,
                TotalFiles = result.TotalFiles,
                TotalSkipped = result.TotalSkipped,
                ErrorCount = result.Errors.Count,
                IsCancelled = result.IsCancelled,
                Trigger = trigger,
                CategorySummary = summary,
            }, result.Categories.SelectMany(c => c.Items).ToList(), cancellationToken).ConfigureAwait(false);

            await _audit.LogAsync(new AuditEntry
            {
                Area = "SmartCleaner",
                Action = "Scan",
                Subject = $"{result.TotalFiles} files / {result.TotalBytes} bytes",
                Outcome = result.IsCancelled ? "Cancelled" : "Success",
                CorrelationId = result.SessionId,
                Detail = trigger,
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            result.Errors.Add("History could not be saved: " + ex.Message);
        }

        return result;
    }

    /// <summary>
    /// Executes a cleanup for the approved categories. The caller must have shown a confirmation
    /// dialog; <paramref name="userAuthorized"/> is the record of that decision.
    /// </summary>
    public async Task<CleanupResult> CleanAsync(
        ScanResult scan,
        IReadOnlyList<string> approvedCategoryIds,
        bool userAuthorized,
        bool emptyRecycleBin,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken,
        string trigger = "Manual")
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(approvedCategoryIds);

        var plan = _executor.CreatePlan(scan, approvedCategoryIds, CleanupMode.Quarantine, userAuthorized);
        var result = await _executor.ExecuteAsync(plan, progress, cancellationToken).ConfigureAwait(false);

        if (emptyRecycleBin
            && approvedCategoryIds.Contains("recycle-bin", StringComparer.OrdinalIgnoreCase)
            && userAuthorized
            && !cancellationToken.IsCancellationRequested)
        {
            var recycleCategory = scan.FindCategory("recycle-bin");
            var measuredBytes = recycleCategory?.TotalBytes ?? 0;
            var measuredItems = recycleCategory?.FilesFound ?? 0;

            if (measuredBytes > 0 || measuredItems > 0)
            {
                var emptied = await _recycleBin.EmptyAsync(true, cancellationToken).ConfigureAwait(false);
                result.Results.Add(new CleanupItemResult
                {
                    Path = "Recycle Bin (all fixed drives)",
                    SizeBytes = emptied ? measuredBytes : 0,
                    CategoryId = "recycle-bin",
                    Outcome = emptied ? CleanupItemOutcome.Deleted : CleanupItemOutcome.Failed,
                    Message = emptied
                        ? $"{measuredItems} item(s) permanently removed by the shell API."
                        : "The Recycle Bin could not be emptied.",
                });
            }
        }

        try
        {
            await _cleanupHistory.SaveCleanupAsync(new CleanupSessionRecord
            {
                SessionId = result.SessionId,
                ScanSessionId = result.ScanSessionId,
                StartedUtc = result.StartedUtc,
                CompletedUtc = result.CompletedUtc,
                RecoveredBytes = result.RecoveredBytes,
                FailedBytes = result.FailedBytes,
                SkippedBytes = result.SkippedBytes,
                Succeeded = result.Succeeded,
                Failed = result.Failed,
                Skipped = result.Skipped,
                Mode = result.Mode,
                IsCancelled = result.IsCancelled,
                Trigger = trigger,
                CategorySummary = BuildResultSummary(result),
            }, result.Results, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await _audit.LogAsync(new AuditEntry
            {
                Area = "SmartCleaner",
                Action = "Clean",
                Subject = "History write failed",
                Outcome = "Failed",
                Detail = ex.Message,
                CorrelationId = result.SessionId,
            }, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>Permanent deletion is only reachable through the recovery page, never here.</summary>
    public static string DescribePlan(CleanupPlan plan) =>
        $"{plan.Items.Count} file(s), {plan.TotalBytes} bytes, mode {plan.Mode}";

    private static string BuildCategorySummary(ScanResult result)
    {
        var builder = new StringBuilder();
        foreach (var category in result.Categories.Where(c => c.Status == CategoryScanStatus.Completed))
        {
            builder.Append(category.Id).Append('|')
                .Append(category.Title).Append('|')
                .Append(category.TotalBytes).Append('|')
                .Append(category.FilesFound).Append(';');
        }

        return builder.ToString();
    }

    private static string BuildResultSummary(CleanupResult result)
    {
        var builder = new StringBuilder();
        foreach (var group in result.Results.GroupBy(r => r.CategoryId))
        {
            var recovered = group.Where(r => r.Outcome is CleanupItemOutcome.Quarantined or CleanupItemOutcome.Deleted)
                .Sum(r => r.SizeBytes);
            builder.Append(group.Key).Append('|')
                .Append(recovered).Append('|')
                .Append(group.Count()).Append(';');
        }

        return builder.ToString();
    }
}
