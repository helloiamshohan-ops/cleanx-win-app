namespace CleanXWIN.Modules.Automation;

using System.Text;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>
/// Executes an automation job. Jobs can only scan, or clean the categories the user explicitly
/// approved inside the job definition. Every cleanup is quarantined, never permanent, and is
/// recorded in history exactly like an interactive run.
/// </summary>
public sealed class AutomationJobRunner
{
    private readonly IJobStore _jobs;
    private readonly IScanner _scanner;
    private readonly ICleanupExecutor _executor;
    private readonly IScanHistoryStore _scanHistory;
    private readonly ICleanupHistoryStore _cleanupHistory;
    private readonly IAuditLogger _audit;
    private readonly IClock _clock;

    public AutomationJobRunner(
        IJobStore jobs,
        IScanner scanner,
        ICleanupExecutor executor,
        IScanHistoryStore scanHistory,
        ICleanupHistoryStore cleanupHistory,
        IAuditLogger audit,
        IClock clock)
    {
        _jobs = jobs ?? throw new ArgumentNullException(nameof(jobs));
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
        _executor = executor ?? throw new ArgumentNullException(nameof(executor));
        _scanHistory = scanHistory ?? throw new ArgumentNullException(nameof(scanHistory));
        _cleanupHistory = cleanupHistory ?? throw new ArgumentNullException(nameof(cleanupHistory));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <summary>Runs a job by id and returns a text outcome suitable for a log file.</summary>
    public async Task<string> RunAsync(string jobId, CancellationToken cancellationToken = default)
    {
        var job = await _jobs.GetAsync(jobId, cancellationToken).ConfigureAwait(false);
        if (job is null)
        {
            return $"Job '{jobId}' was not found.";
        }

        if (job.State == JobState.Deleted)
        {
            return $"Job '{job.Name}' is deleted.";
        }

        var started = _clock.UtcNow;
        var categoryIds = job.Action == JobAction.ApprovedCleanup
            ? job.ApprovedCategoryIds.ToList()
            : Array.Empty<string>().ToList();

        var request = new ScanRequest
        {
            CategoryIds = categoryIds,
            IncludeCautionCategories = true,
            DeepScan = false,
        };

        var scan = await _scanner.ScanAsync(request, null, cancellationToken).ConfigureAwait(false);

        await _scanHistory.SaveScanAsync(new ScanSessionRecord
        {
            SessionId = scan.SessionId,
            StartedUtc = scan.StartedUtc,
            CompletedUtc = scan.CompletedUtc,
            TotalBytes = scan.TotalBytes,
            TotalFiles = scan.TotalFiles,
            TotalSkipped = scan.TotalSkipped,
            ErrorCount = scan.Errors.Count,
            IsCancelled = scan.IsCancelled,
            Trigger = "Automation",
            CategorySummary = BuildScanSummary(scan),
        }, scan.Categories.SelectMany(c => c.Items).ToList(), cancellationToken).ConfigureAwait(false);

        var builder = new StringBuilder();
        builder.AppendLine($"Job: {job.Name} ({job.Id})");
        builder.AppendLine($"Started: {started:u}");
        builder.AppendLine($"Detected: {scan.TotalFiles} file(s), {scan.TotalBytes} byte(s)");

        if (job.Action == JobAction.ApprovedCleanup && categoryIds.Count > 0 && scan.TotalFiles > 0)
        {
            // Automated runs are authorised by the job definition, which recorded explicit approval.
            var plan = _executor.CreatePlan(scan, categoryIds, CleanupMode.Quarantine, userAuthorized: true);
            var result = await _executor.ExecuteAsync(plan, null, cancellationToken).ConfigureAwait(false);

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
                Trigger = "Automation",
                CategorySummary = BuildCleanupSummary(result),
            }, result.Results, cancellationToken).ConfigureAwait(false);

            builder.AppendLine($"Recovered: {result.RecoveredBytes} byte(s) in {result.Succeeded} operation(s)");
            builder.AppendLine($"Failed: {result.Failed}; skipped: {result.Skipped}");
            job.LastRunOutcome = $"Recovered {result.RecoveredBytes} bytes";
        }
        else
        {
            builder.AppendLine("Scan-only job: nothing was removed.");
            job.LastRunOutcome = $"Detected {scan.TotalBytes} bytes";
        }

        job.LastRunUtc = _clock.UtcNow;
        await _jobs.SaveAsync(job, cancellationToken).ConfigureAwait(false);

        await _audit.LogAsync(new AuditEntry
        {
            Area = "Automation",
            Action = "RunJob",
            Subject = job.Name,
            Outcome = "Success",
            Detail = builder.ToString(),
            CorrelationId = job.Id,
        }, cancellationToken).ConfigureAwait(false);

        builder.AppendLine($"Completed: {_clock.UtcNow:u}");
        return builder.ToString();
    }

    /// <summary>Validates a job definition before it is saved.</summary>
    public static IReadOnlyList<string> Validate(ScheduledJob job)
    {
        var problems = new List<string>();

        if (string.IsNullOrWhiteSpace(job.Name))
        {
            problems.Add("A job name is required.");
        }

        if (job.Action == JobAction.ApprovedCleanup && job.ApprovedCategoryIds.Count == 0)
        {
            problems.Add("An approved-cleanup job must reference at least one category.");
        }

        if (!TimeSpan.TryParse(job.TimeOfDay, out var time) || time < TimeSpan.Zero || time >= TimeSpan.FromDays(1))
        {
            problems.Add("The time of day must use the 24-hour HH:mm format.");
        }

        if (job.Kind == ScheduleKind.Monthly && (job.DayOfMonth < 1 || job.DayOfMonth > 28))
        {
            problems.Add("The day of month must be between 1 and 28.");
        }

        if (job.Kind == ScheduleKind.Weekly && (job.DayOfWeek < 0 || job.DayOfWeek > 6))
        {
            problems.Add("The day of week must be between 0 (Sunday) and 6 (Saturday).");
        }

        return problems;
    }

    private static string BuildScanSummary(ScanResult scan)
    {
        var builder = new StringBuilder();
        foreach (var category in scan.Categories.Where(c => c.Status == CategoryScanStatus.Completed))
        {
            builder.Append(category.Id).Append('|').Append(category.Title).Append('|')
                .Append(category.TotalBytes).Append('|').Append(category.FilesFound).Append(';');
        }

        return builder.ToString();
    }

    private static string BuildCleanupSummary(CleanupResult result)
    {
        var builder = new StringBuilder();
        foreach (var group in result.Results.GroupBy(r => r.CategoryId))
        {
            var recovered = group.Where(r => r.Outcome is CleanupItemOutcome.Quarantined or CleanupItemOutcome.Deleted)
                .Sum(r => r.SizeBytes);
            builder.Append(group.Key).Append('|').Append(recovered).Append('|').Append(group.Count()).Append(';');
        }

        return builder.ToString();
    }
}
