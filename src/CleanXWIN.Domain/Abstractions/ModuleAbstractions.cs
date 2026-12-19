namespace CleanXWIN.Domain.Abstractions;

using CleanXWIN.Domain.Models;

/// <summary>Metadata for cleaner categories, derived from the rule catalogue.</summary>
public interface ICategoryCatalog
{
    IReadOnlyList<ScanCategory> CreateCategories();

    IReadOnlyList<PrivacyCategory> CreatePrivacyCategories();
}

/// <summary>Dashboard aggregation.</summary>
public interface IDashboardService
{
    Task<DashboardSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default);
}

/// <summary>Application inventory (registry uninstall entries plus MSIX packages).</summary>
public interface IApplicationInventoryService
{
    Task<IReadOnlyList<InstalledApplication>> GetInstalledApplicationsAsync(CancellationToken cancellationToken = default);
}

/// <summary>Uninstall orchestration including leftover analysis.</summary>
public interface IUninstallService
{
    Task<UninstallOutcome> UninstallAsync(UninstallRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<LeftoverCandidate>> FindLeftoversAsync(InstalledApplication application, CancellationToken cancellationToken = default);
}

/// <summary>Startup entry inventory and safe toggling.</summary>
public interface IStartupInventoryService
{
    Task<IReadOnlyList<StartupEntry>> GetEntriesAsync(CancellationToken cancellationToken = default);

    Task<bool> SetEnabledAsync(StartupToggleRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Conservative registry maintenance.</summary>
public interface IRegistryMaintenanceService
{
    Task<IReadOnlyList<RegistryFinding>> ScanAsync(CancellationToken cancellationToken = default);

    Task<RegistryBackupRecord> CreateBackupAsync(string keyPath, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RegistryBackupRecord>> GetBackupsAsync(CancellationToken cancellationToken = default);

    Task<bool> RestoreBackupAsync(string backupId, bool userConfirmed, CancellationToken cancellationToken = default);
}

/// <summary>Privacy maintenance with explicit impact statements.</summary>
public interface IPrivacyService
{
    IReadOnlyList<PrivacyCategory> GetCategories();

    Task<ScanResult> ScanAsync(IReadOnlyList<string> categoryIds, IProgress<ScanProgress>? progress, CancellationToken cancellationToken);

    Task<CleanupResult> CleanAsync(ScanResult scan, IReadOnlyList<string> categoryIds, bool userAuthorized, IProgress<ScanProgress>? progress, CancellationToken cancellationToken);

    Task<ProcessResult> FlushDnsAsync(CancellationToken cancellationToken = default);
}

/// <summary>Deep analysis helpers (read-only discovery).</summary>
public interface IDeepCleanService
{
    Task<IReadOnlyList<DiscoveredFile>> FindLargeFilesAsync(string root, long minimumBytes, IProgress<ScanProgress>? progress, CancellationToken cancellationToken);

    Task<DuplicateAnalysisResult> FindDuplicatesAsync(string root, long minimumBytes, IProgress<ScanProgress>? progress, CancellationToken cancellationToken);

    Task<IReadOnlyList<string>> FindEmptyFoldersAsync(string root, IProgress<ScanProgress>? progress, CancellationToken cancellationToken);

    Task<IReadOnlyList<DiscoveredFile>> FindOldFilesAsync(string root, int olderThanDays, IProgress<ScanProgress>? progress, CancellationToken cancellationToken);

    Task<IReadOnlyList<DiscoveredFile>> FindBrokenShortcutsAsync(string root, CancellationToken cancellationToken);

    Task<IReadOnlyList<DiscoveredFile>> FindInstallerFilesAsync(string root, IProgress<ScanProgress>? progress, CancellationToken cancellationToken);

    Task<IReadOnlyList<DiscoveredFile>> FindLeftoverApplicationFilesAsync(CancellationToken cancellationToken);
}

/// <summary>Disk usage analysis with treemap-ready tree output.</summary>
public interface IDiskAnalysisService
{
    Task<DiskAnalysisResult> AnalyzeAsync(string rootPath, int maxDepth, IProgress<ScanProgress>? progress, CancellationToken cancellationToken);
}

/// <summary>System optimizer: genuine diagnostics only.</summary>
public interface ISystemOptimizerService
{
    Task<OptimizerReport> GetReportAsync(CancellationToken cancellationToken = default);

    Task<bool> TrySetStorageSenseEnabledAsync(bool enabled, CancellationToken cancellationToken = default);
}

/// <summary>System tools: read-only viewers plus explicitly confirmed privileged launches.</summary>
public interface ISystemToolService
{
    IReadOnlyList<SystemToolDefinition> GetTools();

    Task<ProcessResult> RunAsync(string toolId, bool userConfirmed, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ServiceInfo>> GetServicesAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ScheduledTaskInfo>> GetScheduledTasksAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EventLogRecordDto>> GetRecentEventLogAsync(int count, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DiagnosticItem>> GetDriversAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DiagnosticItem>> GetNetworkAdaptersAsync(CancellationToken cancellationToken = default);
}

/// <summary>Automation jobs backed by the Windows Task Scheduler.</summary>
public interface IScheduleService
{
    Task<IReadOnlyList<ScheduledJob>> GetJobsAsync(CancellationToken cancellationToken = default);

    Task<ScheduledJob> SaveJobAsync(ScheduledJob job, CancellationToken cancellationToken = default);

    Task<bool> SetJobStateAsync(string jobId, JobState state, CancellationToken cancellationToken = default);

    Task<bool> DeleteJobAsync(string jobId, CancellationToken cancellationToken = default);

    Task<string> GetHistoryAsync(CancellationToken cancellationToken = default);
}

/// <summary>Report generation and export.</summary>
public interface IReportService
{
    Task<ReportDocument> BuildCleanupReportAsync(string? sessionId, CancellationToken cancellationToken = default);

    Task<ReportDocument> BuildScanReportAsync(string? sessionId, CancellationToken cancellationToken = default);

    Task<ReportFile> ExportAsync(ReportDocument document, string format, string destinationDirectory, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ReportRecord>> GetHistoryAsync(int count, CancellationToken cancellationToken = default);
}
