namespace CleanXWIN.Domain.Models;

/// <summary>
/// Safety classification of a cleaner rule or a single scan item.
/// </summary>
public enum SafetyLevel
{
    /// <summary>Removable content that Windows or applications regenerate on demand.</summary>
    Safe = 0,

    /// <summary>Removable, but the user may lose convenience data (history, caches).</summary>
    Caution = 1,

    /// <summary>Informational only. Never selected by default and never cleaned automatically.</summary>
    Risky = 2,
}

/// <summary>State of a category during a scan run.</summary>
public enum CategoryScanStatus
{
    Pending = 0,
    Scanning = 1,
    Completed = 2,
    Skipped = 3,
    Failed = 4,
    Cancelled = 5,
}

/// <summary>How an executed cleanup handled the payload.</summary>
public enum CleanupMode
{
    /// <summary>Move into the application quarantine store (default, reversible).</summary>
    Quarantine = 0,

    /// <summary>Permanent delete. Only reachable through explicit confirmation of a purge.</summary>
    PermanentDelete = 1,
}

/// <summary>Per-item outcome of a cleanup execution.</summary>
public enum CleanupItemOutcome
{
    Quarantined = 0,
    Deleted = 1,
    Skipped = 2,
    Failed = 3,
    BlockedBySafetyEngine = 4,
}

/// <summary>Why a candidate path was not selected for cleanup.</summary>
public enum SkipReason
{
    None = 0,
    Locked = 1,
    AccessDenied = 2,
    NotFound = 3,
    ReparsePoint = 4,
    ProtectedPath = 5,
    PatternNotAllowed = 6,
    TooNew = 7,
    Excluded = 8,
    Cancelled = 9,
    Error = 10,
}

/// <summary>Severity used for registry findings and diagnostics.</summary>
public enum FindingSeverity
{
    Informational = 0,
    Low = 1,
    Medium = 2,
    High = 3,
}

/// <summary>How a registry finding should be treated by the UI.</summary>
public enum RegistryActionKind
{
    /// <summary>Report only. The application never proposes deletion.</summary>
    Informational = 0,

    /// <summary>A deterministic fix can be described; still requires explicit approval.</summary>
    ProposedChange = 1,
}

/// <summary>Recurrence of an automation job.</summary>
public enum ScheduleKind
{
    Daily = 0,
    Weekly = 1,
    Monthly = 2,
    Custom = 3,
}

/// <summary>What an automation job is allowed to do when it runs.</summary>
public enum JobAction
{
    ScanOnly = 0,

    /// <summary>Clean only the categories explicitly approved inside the job definition.</summary>
    ApprovedCleanup = 1,
}

/// <summary>Lifecycle state of an automation job.</summary>
public enum JobState
{
    Active = 0,
    Paused = 1,
    Deleted = 2,
}

/// <summary>Completion state of a quarantine record.</summary>
public enum QuarantineState
{
    Quarantined = 0,
    Restored = 1,
    Purged = 2,
    RestoreFailed = 3,
}

/// <summary>Broad domain of a module, used for diagnostics and reporting.</summary>
public enum ModuleArea
{
    Dashboard = 0,
    SmartCleaner = 1,
    DeepCleaner = 2,
    Registry = 3,
    Privacy = 4,
    Uninstaller = 5,
    Startup = 6,
    DiskAnalyzer = 7,
    Optimizer = 8,
    SystemTools = 9,
    Automation = 10,
    Recovery = 11,
    Reports = 12,
    Settings = 13,
    About = 14,
}
