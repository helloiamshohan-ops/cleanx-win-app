namespace CleanXWIN.Engine;

using CleanXWIN.Core.Paths;
using CleanXWIN.Core.Rules;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>
/// Executes approved cleanup plans only. Every item is re-validated by the safety engine directly
/// before it is touched (the scan may be minutes old), operations run sequentially so two
/// destructive actions can never race on the same files, and only verified successes count as
/// recovered bytes.
/// </summary>
public sealed class CleanupExecutor : ICleanupExecutor
{
    private readonly ICleanupRuleProvider _rules;
    private readonly IPathSafetyValidator _safety;
    private readonly IFileSystem _fileSystem;
    private readonly IQuarantineService _quarantine;
    private readonly TemplateExpander _expander;
    private readonly IClock _clock;
    private readonly ISettingsService _settings;
    private readonly IAuditLogger _audit;

    public CleanupExecutor(
        ICleanupRuleProvider rules,
        IPathSafetyValidator safety,
        IFileSystem fileSystem,
        IQuarantineService quarantine,
        TemplateExpander expander,
        IClock clock,
        ISettingsService settings,
        IAuditLogger audit)
    {
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        _safety = safety ?? throw new ArgumentNullException(nameof(safety));
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _quarantine = quarantine ?? throw new ArgumentNullException(nameof(quarantine));
        _expander = expander ?? throw new ArgumentNullException(nameof(expander));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
    }

    /// <inheritdoc />
    public CleanupPlan CreatePlan(ScanResult scan, IEnumerable<string> categoryIds, CleanupMode mode, bool userAuthorized)
    {
        ArgumentNullException.ThrowIfNull(scan);

        var wanted = categoryIds?.ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var plan = new CleanupPlan
        {
            ScanSessionId = scan.SessionId,
            Mode = mode,
            UserAuthorized = userAuthorized,
        };

        foreach (var category in scan.Categories)
        {
            if (wanted.Count > 0 && !wanted.Contains(category.Id))
            {
                continue;
            }

            if (category.Status != CategoryScanStatus.Completed)
            {
                plan.Notes.Add($"{category.Title}: skipped because the category did not complete.");
                continue;
            }

            if (category.SafetyLevel == SafetyLevel.Risky)
            {
                plan.Notes.Add($"{category.Title}: risky categories are never cleaned.");
                continue;
            }

            foreach (var item in category.Items.Where(i => i.IsEligible && i.SafetyLevel != SafetyLevel.Risky))
            {
                plan.Items.Add(item);
            }
        }

        return plan;
    }

    /// <inheritdoc />
    public CleanupPlan CreatePlanFromItems(IEnumerable<ScanItem> items, string scanSessionId, CleanupMode mode, bool userAuthorized)
    {
        ArgumentNullException.ThrowIfNull(items);

        var plan = new CleanupPlan
        {
            ScanSessionId = scanSessionId,
            Mode = mode,
            UserAuthorized = userAuthorized,
        };

        foreach (var item in items.Where(i => i.IsEligible && i.SafetyLevel != SafetyLevel.Risky))
        {
            plan.Items.Add(item);
        }

        return plan;
    }

    /// <inheritdoc />
    public async Task<CleanupResult> ExecuteAsync(CleanupPlan plan, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);

        if (!plan.UserAuthorized)
        {
            throw new InvalidOperationException("Cleanup refused: the plan has no explicit user authorization.");
        }

        if (plan.Mode == CleanupMode.PermanentDelete && plan.Items.Count > 0)
        {
            throw new InvalidOperationException(
                "Permanent deletion must go through the quarantine store and an explicit purge confirmation.");
        }

        var result = new CleanupResult
        {
            SessionId = Guid.NewGuid().ToString("N"),
            ScanSessionId = plan.ScanSessionId,
            Mode = plan.Mode,
            StartedUtc = _clock.UtcNow,
        };

        await _audit.LogAsync(new AuditEntry
        {
            Area = "Cleanup",
            Action = "ExecutePlan",
            Subject = $"{plan.Items.Count} item(s), {plan.TotalBytes} bytes",
            Outcome = "Started",
            CorrelationId = result.SessionId,
        }, cancellationToken).ConfigureAwait(false);

        var index = 0;
        foreach (var item in plan.Items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            index++;

            var rule = _rules.Find(item.RuleId);
            if (rule is null)
            {
                result.Results.Add(new CleanupItemResult
                {
                    Path = item.Path,
                    SizeBytes = item.SizeBytes,
                    CategoryId = item.CategoryId,
                    Outcome = CleanupItemOutcome.BlockedBySafetyEngine,
                    Message = $"Unknown cleaner rule '{item.RuleId}'.",
                });
                continue;
            }

            var roots = new List<string>();
            foreach (var template in rule.LocationTemplates)
            {
                roots.AddRange(_expander.Expand(template, cancellationToken));
            }

            var context = new SafetyContext
            {
                Rule = rule,
                AllowedRoots = roots,
                WhitelistedPaths = _settings.Current.WhitelistedPaths,
                IsAutomatedRun = false,
                UserAuthorized = plan.UserAuthorized,
                NowUtc = _clock.UtcNow,
            };

            var assessment = _safety.Validate(item.Path, context);
            if (!assessment.IsAllowed)
            {
                result.Results.Add(new CleanupItemResult
                {
                    Path = item.Path,
                    SizeBytes = item.SizeBytes,
                    CategoryId = item.CategoryId,
                    Outcome = CleanupItemOutcome.BlockedBySafetyEngine,
                    Message = assessment.Explanation,
                });
                continue;
            }

            long actualSize;
            try
            {
                actualSize = _fileSystem.GetFileSize(assessment.CanonicalPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                result.Results.Add(new CleanupItemResult
                {
                    Path = item.Path,
                    SizeBytes = item.SizeBytes,
                    CategoryId = item.CategoryId,
                    Outcome = CleanupItemOutcome.Skipped,
                    Message = "Metadata could not be read: " + ex.Message,
                });
                continue;
            }

            try
            {
                var quarantined = await _quarantine.QuarantineAsync(item, result.SessionId, cancellationToken).ConfigureAwait(false);

                // The move is only accepted when the source really disappeared.
                var sourceGone = !_fileSystem.FileExists(assessment.CanonicalPath);
                if (!sourceGone)
                {
                    result.Results.Add(new CleanupItemResult
                    {
                        Path = item.Path,
                        SizeBytes = actualSize,
                        CategoryId = item.CategoryId,
                        Outcome = CleanupItemOutcome.Failed,
                        Message = "The file still exists after being quarantined; counted as failed.",
                    });
                    continue;
                }

                result.Results.Add(new CleanupItemResult
                {
                    Path = item.Path,
                    SizeBytes = actualSize,
                    CategoryId = item.CategoryId,
                    Outcome = CleanupItemOutcome.Quarantined,
                    Message = "Moved to quarantine (reversible).",
                    QuarantineId = quarantined.Id,
                });
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                result.Results.Add(new CleanupItemResult
                {
                    Path = item.Path,
                    SizeBytes = actualSize,
                    CategoryId = item.CategoryId,
                    Outcome = CleanupItemOutcome.Failed,
                    Message = ex.Message,
                });
            }

            if (index % 25 == 0 || index == plan.Items.Count)
            {
                progress?.Report(new ScanProgress(item.CategoryId, item.Path, index, result.RecoveredBytes, (double)index / Math.Max(1, plan.Items.Count)));
            }
        }

        result.CompletedUtc = _clock.UtcNow;

        await _audit.LogAsync(new AuditEntry
        {
            Area = "Cleanup",
            Action = "ExecutePlan",
            Subject = $"{result.Succeeded} succeeded, {result.Failed} failed, {result.Skipped} skipped",
            Outcome = result.Failed > 0 ? "Partial" : "Success",
            Detail = $"{result.RecoveredBytes} bytes quarantined",
            CorrelationId = result.SessionId,
        }, cancellationToken).ConfigureAwait(false);

        return result;
    }
}
