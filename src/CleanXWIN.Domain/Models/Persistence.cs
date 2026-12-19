namespace CleanXWIN.Domain.Models;

/// <summary>Persisted application settings. Serialised as JSON inside SQLite.</summary>
public sealed class AppSettings
{
    public string Theme { get; set; } = "Dark";
    public bool StartWithWindows { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    public bool ShowNotifications { get; set; } = true;
    public bool ConfirmBeforeCleanup { get; set; } = true;
    public bool UseQuarantineByDefault { get; set; } = true;
    public int QuarantineRetentionDays { get; set; } = 30;
    public int ScanMaxItemsPerCategory { get; set; } = 5000;
    public long LargeFileThresholdBytes { get; set; } = 100L * 1024 * 1024;
    public int LargeFileAgeDays { get; set; } = 180;
    public bool IncludeCautionCategoriesByDefault { get; set; } = true;
    public bool EnableDiagnosticsLog { get; set; } = true;
    public string Language { get; set; } = "en";
    public bool CheckForUpdates { get; set; }
    public string? LastSelectedPage { get; set; }
    public List<string> WhitelistedPaths { get; set; } = new();
    public List<string> IgnoredCategoryIds { get; set; } = new();
    public List<string> DisabledRuleIds { get; set; } = new();
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;

    public AppSettings Clone()
    {
        var clone = (AppSettings)MemberwiseClone();
        clone.WhitelistedPaths = new List<string>(WhitelistedPaths);
        clone.IgnoredCategoryIds = new List<string>(IgnoredCategoryIds);
        clone.DisabledRuleIds = new List<string>(DisabledRuleIds);
        return clone;
    }
}

/// <summary>An audit record. Audit entries are append-only.</summary>
public sealed class AuditEntry
{
    public long Id { get; set; }
    public DateTime TimestampUtc { get; init; } = DateTime.UtcNow;
    public string Area { get; init; } = "General";
    public string Action { get; init; } = string.Empty;
    public string? Subject { get; init; }
    public string Outcome { get; init; } = "Info";
    public string? Detail { get; init; }
    public string? CorrelationId { get; init; }
}

/// <summary>A quarantined file with everything needed to restore it.</summary>
public sealed class QuarantineItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string OriginalPath { get; init; } = string.Empty;
    public string StoredPath { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public string Sha256 { get; init; } = string.Empty;
    public DateTime QuarantinedUtc { get; init; } = DateTime.UtcNow;
    public DateTime? RestoredUtc { get; set; }
    public DateTime? PurgedUtc { get; set; }
    public QuarantineState State { get; set; } = QuarantineState.Quarantined;
    public string SessionId { get; init; } = string.Empty;
    public string CategoryId { get; init; } = string.Empty;
    public string? Note { get; set; }
}

/// <summary>Persisted scan session summary.</summary>
public sealed class ScanSessionRecord
{
    public string SessionId { get; init; } = Guid.NewGuid().ToString("N");
    public DateTime StartedUtc { get; init; } = DateTime.UtcNow;
    public DateTime CompletedUtc { get; init; } = DateTime.UtcNow;
    public long TotalBytes { get; init; }
    public int TotalFiles { get; init; }
    public int TotalSkipped { get; init; }
    public int ErrorCount { get; init; }
    public bool IsCancelled { get; init; }
    public string Trigger { get; init; } = "Manual";
    public string CategorySummary { get; init; } = string.Empty;
}

/// <summary>Persisted cleanup session summary including per-category breakdown.</summary>
public sealed class CleanupSessionRecord
{
    public string SessionId { get; init; } = Guid.NewGuid().ToString("N");
    public string ScanSessionId { get; init; } = string.Empty;
    public DateTime StartedUtc { get; init; } = DateTime.UtcNow;
    public DateTime CompletedUtc { get; init; } = DateTime.UtcNow;
    public long RecoveredBytes { get; init; }
    public long FailedBytes { get; init; }
    public long SkippedBytes { get; init; }
    public int Succeeded { get; init; }
    public int Failed { get; init; }
    public int Skipped { get; init; }
    public CleanupMode Mode { get; init; }
    public bool IsCancelled { get; init; }
    public string Trigger { get; init; } = "Manual";
    public string CategorySummary { get; init; } = string.Empty;
}

/// <summary>Aggregate row for the reports page.</summary>
public sealed class CleanupStatRow
{
    public string CategoryId { get; init; } = string.Empty;
    public long RecoveredBytes { get; init; }
    public int Operations { get; init; }
    public DateTime LastOperationUtc { get; init; }
}

/// <summary>A scheduled automation job as stored by the application.</summary>
public sealed class ScheduledJob
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "New job";
    public ScheduleKind Kind { get; set; } = ScheduleKind.Daily;
    public JobAction Action { get; set; } = JobAction.ScanOnly;
    public string TimeOfDay { get; set; } = "03:00";
    public int DayOfWeek { get; set; } = 1;
    public int DayOfMonth { get; set; } = 1;
    public string? CustomCron { get; set; }
    public JobState State { get; set; } = JobState.Paused;
    public List<string> ApprovedCategoryIds { get; set; } = new();
    public bool NotifyOnCompletion { get; set; } = true;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastRunUtc { get; set; }
    public string? LastRunOutcome { get; set; }
    public string? WindowsTaskName { get; set; }
}

/// <summary>A persisted report descriptor.</summary>
public sealed class ReportRecord
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Kind { get; init; } = "Cleanup";
    public DateTime CreatedUtc { get; init; } = DateTime.UtcNow;
    public string Title { get; init; } = string.Empty;
    public string FilePath { get; init; } = string.Empty;
    public string Format { get; init; } = "HTML";
    public long SizeBytes { get; init; }
}

/// <summary>Result of a duplicate analysis run.</summary>
public sealed class DuplicateAnalysisResult
{
    public List<DuplicateGroup> Groups { get; } = new();
    public int FilesInspected { get; set; }
    public long PotentialSavingsBytes => Groups.Sum(g => g.PotentialSavings);
}

/// <summary>Result of a disk analysis run.</summary>
public sealed class DiskAnalysisResult
{
    public string RootPath { get; init; } = string.Empty;
    public DiskNode? Root { get; set; }
    public List<DiscoveredFile> LargestFiles { get; } = new();
    public List<ExtensionStat> Extensions { get; } = new();
    public List<string> Errors { get; } = new();
    public long TotalBytes { get; set; }
    public int TotalFiles { get; set; }
    public int TotalFolders { get; set; }
    public TimeSpan Duration { get; set; }
}

/// <summary>Summary of a quarantine purge evaluation.</summary>
public sealed class PurgePlan
{
    public List<QuarantineItem> ExpiredItems { get; } = new();
    public long TotalBytes => ExpiredItems.Sum(i => i.SizeBytes);
}

/// <summary>Result of a restore operation.</summary>
public sealed class RestoreResult
{
    public string QuarantineId { get; init; } = string.Empty;
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;
    public bool HashVerified { get; init; }
}
