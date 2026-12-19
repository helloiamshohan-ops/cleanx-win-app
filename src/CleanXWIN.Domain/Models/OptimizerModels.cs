namespace CleanXWIN.Domain.Models;

/// <summary>One measurable diagnostic with an explanation of what it means.</summary>
public sealed class DiagnosticItem
{
    public string Title { get; init; } = string.Empty;
    public string Status { get; init; } = "Unknown";
    public string Detail { get; init; } = string.Empty;

    /// <summary>What the information means and what a change would affect.</summary>
    public string Explanation { get; init; } = string.Empty;

    /// <summary>How the user can reverse any change. Empty when nothing was changed.</summary>
    public string Reversibility { get; init; } = string.Empty;

    public FindingSeverity Severity { get; init; } = FindingSeverity.Informational;
}

/// <summary>Aggregated, read-only optimizer report. CleanX WIN does not apply registry "tweaks".</summary>
public sealed class OptimizerReport
{
    public DateTime CapturedUtc { get; init; } = DateTime.UtcNow;
    public string MemorySummary { get; init; } = string.Empty;
    public string DiskSummary { get; init; } = string.Empty;
    public string PowerPlanName { get; init; } = "Unknown";
    public bool StorageSenseEnabled { get; init; }
    public string StorageSenseSummary { get; init; } = string.Empty;
    public string WindowsUpdateSummary { get; init; } = string.Empty;
    public string NetworkSummary { get; init; } = string.Empty;
    public string BackgroundAppsSummary { get; init; } = string.Empty;
    public List<DiagnosticItem> Diagnostics { get; } = new();
}

/// <summary>Dashboard aggregate built exclusively from persisted history and live counters.</summary>
public sealed class DashboardSnapshot
{
    public SystemSnapshot System { get; init; } = new();
    public DateTime? LastScanUtc { get; init; }
    public DateTime? LastCleanupUtc { get; init; }
    public long LifetimeRecoveredBytes { get; init; }
    public int QuarantinedItems { get; init; }
    public long QuarantinedBytes { get; init; }
    public int HealthScore { get; init; }
    public string HealthSummary { get; init; } = string.Empty;
    public List<CleanupSessionRecord> RecentCleanups { get; init; } = new();
    public List<DiagnosticItem> Highlights { get; } = new();
}

/// <summary>Request to uninstall an application through its registered Windows command.</summary>
public sealed class UninstallRequest
{
    public required InstalledApplication Application { get; init; }

    /// <summary>True only after an explicit confirmation dialog.</summary>
    public bool UserConfirmed { get; init; }

    /// <summary>Performs a quiet uninstall using the registered QuietUninstallString when available.</summary>
    public bool Silent { get; init; }
}

/// <summary>Outcome of an uninstall attempt plus leftover analysis.</summary>
public sealed class UninstallOutcome
{
    public bool Started { get; init; }
    public bool Completed { get; init; }
    public string Message { get; init; } = string.Empty;
    public List<LeftoverCandidate> Leftovers { get; } = new();
    public long LeftoverBytes => Leftovers.Sum(l => l.SizeBytes);
}

/// <summary>Data needed to render a cleanup or scan report.</summary>
public sealed class ReportDocument
{
    public string Title { get; init; } = string.Empty;
    public string Kind { get; init; } = "Cleanup";
    public DateTime GeneratedUtc { get; init; } = DateTime.UtcNow;
    public string Summary { get; init; } = string.Empty;
    public List<ReportRow> Rows { get; } = new();
    public List<string> Notes { get; } = new();
}

/// <summary>One row inside a report document.</summary>
public sealed class ReportRow
{
    public string Category { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public long Bytes { get; init; }
    public int Count { get; init; }
    public string Outcome { get; init; } = string.Empty;
}

/// <summary>Result of generating a report file.</summary>
public sealed class ReportFile
{
    public required string FilePath { get; init; }
    public required string Format { get; init; }
    public long SizeBytes { get; init; }
}
