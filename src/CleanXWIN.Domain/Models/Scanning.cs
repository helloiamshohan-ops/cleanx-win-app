namespace CleanXWIN.Domain.Models;

/// <summary>
/// A single candidate file discovered by a scan. Items are never deleted directly;
/// they must be validated by the safety engine and approved inside a cleanup plan.
/// </summary>
public sealed class ScanItem
{
    public string Path { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public DateTime LastWriteUtc { get; init; }
    public string CategoryId { get; init; } = string.Empty;
    public string RuleId { get; init; } = string.Empty;
    public SafetyLevel SafetyLevel { get; init; }
    public bool IsEligible { get; init; } = true;
    public SkipReason SkipReason { get; init; } = SkipReason.None;
    public string? SkipDetail { get; init; }

    public string FileName => System.IO.Path.GetFileName(Path);

    public string Extension => System.IO.Path.GetExtension(Path);
}

/// <summary>Result bucket for one cleaner category.</summary>
public sealed class ScanCategory
{
    public string Id { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Group { get; init; } = "Windows";
    public SafetyLevel SafetyLevel { get; init; } = SafetyLevel.Safe;
    public bool SelectedByDefault { get; init; } = true;

    /// <summary>
    /// When set, cleanup is performed by a dedicated OS mechanism (for example the shell
    /// recycle-bin API) instead of per-file quarantine.
    /// </summary>
    public string? SpecialActionId { get; init; }

    /// <summary>Measured size for shell categories that are not file enumerations.</summary>
    public long? OverrideTotalBytes { get; set; }

    /// <summary>Measured item count for shell categories.</summary>
    public int? OverrideFileCount { get; set; }

    public CategoryScanStatus Status { get; set; } = CategoryScanStatus.Pending;
    public string? StatusDetail { get; set; }
    public List<ScanItem> Items { get; } = new();

    /// <summary>
    /// Candidates blocked by a safety rule that are not retained as detail rows (for example files
    /// that are too recent). They are still counted so a scan cannot silently hide skipped work.
    /// </summary>
    public int SkippedNotRetained { get; set; }

    public long TotalBytes => OverrideTotalBytes ?? Items.Where(i => i.IsEligible).Sum(i => i.SizeBytes);
    public int FilesFound => OverrideFileCount ?? Items.Count(i => i.IsEligible);
    public int FilesSkipped => Items.Count(i => !i.IsEligible) + SkippedNotRetained;
}

/// <summary>Incremental progress emitted while scanning or cleaning.</summary>
public readonly record struct ScanProgress(
    string CategoryId,
    string? CurrentPath,
    int FilesProcessed,
    long BytesDiscovered,
    double? PercentOfCategory);

/// <summary>Request for a scan run.</summary>
public sealed class ScanRequest
{
    public IReadOnlyList<string> CategoryIds { get; init; } = Array.Empty<string>();
    public bool IncludeCautionCategories { get; init; } = true;
    public bool IncludeRiskyCategories { get; init; }
    public bool DeepScan { get; init; }

    /// <summary>Include the privacy-maintenance categories in this run.</summary>
    public bool IncludePrivacyCategories { get; init; }

    /// <summary>
    /// True when the scan belongs to an unattended automation job. Rules that require an
    /// interactive confirmation are then skipped by the safety engine.
    /// </summary>
    public bool IsAutomated { get; init; }
    public long MinLargeFileBytes { get; init; } = 100L * 1024 * 1024;
    public int MaxItemsPerCategory { get; init; } = 5000;
}

/// <summary>Full result of a scan run.</summary>
public sealed class ScanResult
{
    public string SessionId { get; init; } = Guid.NewGuid().ToString("N");
    public DateTime StartedUtc { get; init; } = DateTime.UtcNow;
    public DateTime CompletedUtc { get; set; } = DateTime.UtcNow;
    public bool IsCancelled { get; set; }
    public List<ScanCategory> Categories { get; } = new();
    public List<string> Errors { get; } = new();

    public long TotalBytes => Categories.Where(c => c.Status == CategoryScanStatus.Completed).Sum(c => c.TotalBytes);
    public int TotalFiles => Categories.Where(c => c.Status == CategoryScanStatus.Completed).Sum(c => c.FilesFound);
    public int TotalSkipped => Categories.Where(c => c.Status == CategoryScanStatus.Completed).Sum(c => c.FilesSkipped);
    public TimeSpan Duration => CompletedUtc - StartedUtc;

    public ScanCategory? FindCategory(string id) => Categories.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// A declarative cleaner rule. Rules are the only way the application learns about paths;
/// no deletion path is hard-coded inside the executor.
/// </summary>
public sealed class CleanupRule
{
    public string Id { get; init; } = string.Empty;
    public string CategoryId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;

    /// <summary>Environment-variable based location templates, e.g. <c>%TEMP%</c>.</summary>
    public IReadOnlyList<string> LocationTemplates { get; init; } = Array.Empty<string>();

    /// <summary>Glob patterns such as <c>*.tmp</c>. Empty means "all files".</summary>
    public IReadOnlyList<string> IncludePatterns { get; init; } = Array.Empty<string>();

    /// <summary>File-name globs that must never be selected, even if a pattern would match.</summary>
    public IReadOnlyList<string> ExcludedFileNames { get; init; } = Array.Empty<string>();

    /// <summary>Directory names that must never be entered below the location.</summary>
    public IReadOnlyList<string> ExcludedDirectoryNames { get; init; } = Array.Empty<string>();

    /// <summary>Only files older than this are eligible. Null means no age limit.</summary>
    public TimeSpan? MinimumAge { get; init; }

    /// <summary>Hard allow-list of file extensions. Empty means "derived from include patterns".</summary>
    public IReadOnlyList<string> AllowedExtensions { get; init; } = Array.Empty<string>();

    public SafetyLevel SafetyLevel { get; init; } = SafetyLevel.Safe;
    public bool RecurseSubdirectories { get; init; } = true;
    public bool RequiresElevation { get; init; }
    public bool IsEnabledByDefault { get; init; } = true;

    /// <summary>When true the rule is excluded from every automated (scheduled) cleanup.</summary>
    public bool RequiresInteractiveApproval { get; init; }

    /// <summary>Minimum Windows build the rule targets. 0 means "all supported builds".</summary>
    public int MinimumWindowsBuild { get; init; }
    public string RecoveryPolicy { get; init; } = "Quarantine";

    public IReadOnlyList<string> SupportedWindowsVersions { get; init; } = Array.Empty<string>();
}

/// <summary>Aggregated, user-approved work list produced from a scan.</summary>
public sealed class CleanupPlan
{
    public string SessionId { get; init; } = Guid.NewGuid().ToString("N");
    public string ScanSessionId { get; init; } = string.Empty;
    public CleanupMode Mode { get; init; } = CleanupMode.Quarantine;
    public bool UserAuthorized { get; init; }
    public DateTime CreatedUtc { get; init; } = DateTime.UtcNow;
    public List<ScanItem> Items { get; init; } = new();
    public List<string> Notes { get; } = new();

    public long TotalBytes => Items.Sum(i => i.SizeBytes);
}

/// <summary>Result of one attempted cleanup operation.</summary>
public sealed class CleanupItemResult
{
    public string Path { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public string CategoryId { get; init; } = string.Empty;
    public CleanupItemOutcome Outcome { get; init; }
    public string? Message { get; init; }
    public string? QuarantineId { get; init; }
}

/// <summary>Full result of a cleanup execution.</summary>
public sealed class CleanupResult
{
    public string SessionId { get; init; } = Guid.NewGuid().ToString("N");
    public string ScanSessionId { get; init; } = string.Empty;
    public CleanupMode Mode { get; init; } = CleanupMode.Quarantine;
    public DateTime StartedUtc { get; init; } = DateTime.UtcNow;
    public DateTime CompletedUtc { get; set; } = DateTime.UtcNow;
    public bool IsCancelled { get; set; }
    public List<CleanupItemResult> Results { get; } = new();

    /// <summary>Bytes actually recovered. Failed and skipped items are never counted.</summary>
    public long RecoveredBytes => Results
        .Where(r => r.Outcome is CleanupItemOutcome.Quarantined or CleanupItemOutcome.Deleted)
        .Sum(r => r.SizeBytes);

    public long FailedBytes => Results.Where(r => r.Outcome == CleanupItemOutcome.Failed).Sum(r => r.SizeBytes);
    public long SkippedBytes => Results.Where(r => r.Outcome is CleanupItemOutcome.Skipped or CleanupItemOutcome.BlockedBySafetyEngine).Sum(r => r.SizeBytes);
    public int Succeeded => Results.Count(r => r.Outcome is CleanupItemOutcome.Quarantined or CleanupItemOutcome.Deleted);
    public int Failed => Results.Count(r => r.Outcome == CleanupItemOutcome.Failed);
    public int Skipped => Results.Count(r => r.Outcome is CleanupItemOutcome.Skipped or CleanupItemOutcome.BlockedBySafetyEngine);
}

/// <summary>Verdict returned by the central safety engine.</summary>
public sealed class SafetyAssessment
{
    public bool IsAllowed { get; init; }
    public string CanonicalPath { get; init; } = string.Empty;
    public string? RuleId { get; init; }
    public SkipReason Reason { get; init; } = SkipReason.None;
    public string Explanation { get; init; } = string.Empty;
    public IReadOnlyList<string> Violations { get; init; } = Array.Empty<string>();

    public static SafetyAssessment Allowed(string canonicalPath, string? ruleId) => new()
    {
        IsAllowed = true,
        CanonicalPath = canonicalPath,
        RuleId = ruleId,
        Explanation = "Path passed all safety checks.",
    };

    public static SafetyAssessment Denied(string canonicalPath, SkipReason reason, string explanation, params string[] violations) => new()
    {
        IsAllowed = false,
        CanonicalPath = canonicalPath,
        Reason = reason,
        Explanation = explanation,
        Violations = violations,
    };
}

/// <summary>Context for a safety evaluation.</summary>
public sealed class SafetyContext
{
    public required CleanupRule Rule { get; init; }
    public required IReadOnlyList<string> AllowedRoots { get; init; }

    /// <summary>User-defined paths that must never be touched, matched as prefixes.</summary>
    public IReadOnlyList<string> WhitelistedPaths { get; init; } = Array.Empty<string>();

    public bool IsAutomatedRun { get; init; }

    /// <summary>True only when the caller has explicitly authorised a destructive operation.</summary>
    public bool UserAuthorized { get; init; }

    /// <summary>
    /// True while a scan is only measuring candidates. Measurement never touches a file, so it does
    /// not require authorisation; execution always does.
    /// </summary>
    public bool IsReadOnlyMeasurement { get; init; }
    public DateTime NowUtc { get; init; } = DateTime.UtcNow;
}
