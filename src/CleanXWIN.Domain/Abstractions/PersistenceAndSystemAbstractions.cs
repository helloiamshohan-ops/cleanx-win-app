namespace CleanXWIN.Domain.Abstractions;

using CleanXWIN.Domain.Models;

/// <summary>Persistence for scan sessions and items.</summary>
public interface IScanHistoryStore
{
    Task SaveScanAsync(ScanSessionRecord record, IReadOnlyList<ScanItem> items, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ScanSessionRecord>> GetRecentScansAsync(int count, CancellationToken cancellationToken = default);

    Task<DateTime?> GetLastScanUtcAsync(CancellationToken cancellationToken = default);
}

/// <summary>Persistence for cleanup sessions, operations and report aggregates.</summary>
public interface ICleanupHistoryStore
{
    Task SaveCleanupAsync(CleanupSessionRecord record, IReadOnlyList<CleanupItemResult> operations, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CleanupSessionRecord>> GetRecentCleanupsAsync(int count, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CleanupStatRow>> GetCategoryStatsAsync(CancellationToken cancellationToken = default);

    Task<DateTime?> GetLastCleanupUtcAsync(CancellationToken cancellationToken = default);

    Task<long> GetLifetimeRecoveredBytesAsync(CancellationToken cancellationToken = default);
}

/// <summary>Persistence for quarantine records.</summary>
public interface IQuarantineStore
{
    Task AddAsync(QuarantineItem item, CancellationToken cancellationToken = default);

    Task UpdateAsync(QuarantineItem item, CancellationToken cancellationToken = default);

    Task<QuarantineItem?> GetAsync(string id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<QuarantineItem>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<QuarantineItem>> GetExpiredAsync(DateTime olderThanUtc, CancellationToken cancellationToken = default);
}

/// <summary>Persistence for audit entries (SQLite mirror of the log file).</summary>
public interface IAuditStore
{
    Task AppendAsync(AuditEntry entry, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AuditEntry>> GetRecentAsync(int count, CancellationToken cancellationToken = default);
}

/// <summary>Persistence for automation jobs.</summary>
public interface IJobStore
{
    Task<IReadOnlyList<ScheduledJob>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<ScheduledJob?> GetAsync(string id, CancellationToken cancellationToken = default);

    Task SaveAsync(ScheduledJob job, CancellationToken cancellationToken = default);

    Task DeleteAsync(string id, CancellationToken cancellationToken = default);
}

/// <summary>Persistence for settings and reports.</summary>
public interface IAppDataStore
{
    Task<AppSettings?> LoadSettingsAsync(CancellationToken cancellationToken = default);

    Task SaveSettingsAsync(AppSettings settings, CancellationToken cancellationToken = default);

    Task SaveReportAsync(ReportRecord record, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ReportRecord>> GetReportsAsync(int count, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AuditEntry>> GetAuditLogAsync(int count, CancellationToken cancellationToken = default);

    Task<string> CreateBackupAsync(string destinationDirectory, CancellationToken cancellationToken = default);

    Task<bool> CheckIntegrityAsync(CancellationToken cancellationToken = default);

    Task<int> GetSchemaVersionAsync(CancellationToken cancellationToken = default);
}

/// <summary>Windows system information (real measurements only).</summary>
public interface ISystemInfoService
{
    Task<SystemSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default);
}

/// <summary>Runs external processes with captured output. Never used with untrusted, free-form input.</summary>
public interface IProcessRunner
{
    Task<ProcessResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken = default);

    /// <summary>Launches an elevated process through the Windows UAC prompt (ShellExecute "runas").</summary>
    bool LaunchElevated(string fileName, string arguments, out string? error);

    /// <summary>
    /// Launches a process with its normal UI (ShellExecute, no elevation request). Used for
    /// registered uninstallers, which show their own interface and prompt for elevation themselves.
    /// </summary>
    bool Launch(string fileName, string arguments, out string? error);
}

/// <summary>Parameters for <see cref="IProcessRunner.RunAsync"/>.</summary>
public sealed class ProcessRunRequest
{
    public required string FileName { get; init; }
    public string Arguments { get; init; } = string.Empty;
    public int TimeoutSeconds { get; init; } = 120;
    public bool CaptureOutput { get; init; } = true;
    public string? WorkingDirectory { get; init; }

    /// <summary>Only verified internal command lines may set this.</summary>
    public bool AllowShellExecution { get; init; }
}

/// <summary>Read-only registry access abstraction used by inventory modules.</summary>
public interface IRegistryAccessor
{
    IReadOnlyList<RegistryKeyRef> GetSubKeys(RegistryHiveKind hive, string subKeyPath);

    IReadOnlyList<RegistryValueRef> GetValues(RegistryHiveKind hive, string subKeyPath);

    RegistryValueRef? GetValue(RegistryHiveKind hive, string subKeyPath, string valueName);

    bool KeyExists(RegistryHiveKind hive, string subKeyPath);

    /// <summary>Deletes a value after an explicit, user-approved plan. Returns false when the key/value is protected.</summary>
    bool TryDeleteValue(RegistryHiveKind hive, string subKeyPath, string valueName, out string? error);

    bool TrySetValue(RegistryHiveKind hive, string subKeyPath, string valueName, string value, out string? error);

    RegistryKeyRef? CreateSubKey(RegistryHiveKind hive, string subKeyPath, out string? error);
}

/// <summary>Supported registry hives.</summary>
public enum RegistryHiveKind
{
    CurrentUser = 0,
    LocalMachine = 1,
    LocalMachine32 = 2,
    Users = 3,
}

/// <summary>Registry key reference.</summary>
public sealed class RegistryKeyRef
{
    public required string Name { get; init; }
    public required string FullPath { get; init; }
    public required RegistryHiveKind Hive { get; init; }
}

/// <summary>Registry value reference.</summary>
public sealed class RegistryValueRef
{
    public required string Name { get; init; }
    public string? Value { get; init; }
    public required string ValueKind { get; init; }
    public required string KeyPath { get; init; }
    public required RegistryHiveKind Hive { get; init; }
}
