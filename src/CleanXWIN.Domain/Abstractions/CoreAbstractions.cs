namespace CleanXWIN.Domain.Abstractions;

/// <summary>Injectable clock so time-dependent rules can be tested deterministically.</summary>
public interface IClock
{
    DateTime UtcNow { get; }
    DateTime Now { get; }
}

/// <summary>Environment/platform facts the core engine needs, without touching Windows APIs directly.</summary>
public interface IPlatformInfo
{
    /// <summary>Windows build number, or 0 when unknown.</summary>
    int WindowsBuild { get; }

    bool IsWindows { get; }

    bool IsElevated { get; }

    string MachineName { get; }

    /// <summary>Expands environment variables such as <c>%TEMP%</c>.</summary>
    string ExpandEnvironmentVariables(string value);

    /// <summary>Well-known folder path by key (LocalAppData, RoamingAppData, Temp, Windows, System32, ProgramFiles, UserProfile, ...).</summary>
    string? GetKnownFolder(string key);

    /// <summary>Application data directory used for the database, logs and quarantine.</summary>
    string AppDataDirectory { get; }
}

/// <summary>Result of reading one directory entry.</summary>
public readonly record struct FileEntry(string Path, long SizeBytes, DateTime LastWriteUtc, bool IsDirectory);

/// <summary>
/// Thin, mockable abstraction over the file system. All destructive modules must use
/// this instead of <see cref="System.IO"/> so behaviour can be verified in tests.
/// </summary>
public interface IFileSystem
{
    bool FileExists(string path);

    bool DirectoryExists(string path);

    /// <summary>
    /// Enumerates files below <paramref name="root"/>. Reparse points are never traversed.
    /// Inaccessible entries are skipped and reported through <paramref name="onError"/>.
    /// </summary>
    IEnumerable<string> EnumerateFiles(
        string root,
        bool recurse,
        IReadOnlyCollection<string>? excludedDirectoryNames = null,
        Action<string, Exception>? onError = null,
        CancellationToken cancellationToken = default);

    IEnumerable<string> EnumerateDirectories(
        string root,
        bool recurse,
        IReadOnlyCollection<string>? excludedDirectoryNames = null,
        Action<string, Exception>? onError = null,
        CancellationToken cancellationToken = default);

    long GetFileSize(string path);

    DateTime GetLastWriteTimeUtc(string path);

    FileAttributes GetAttributes(string path);

    bool IsReparsePoint(string path);

    void CreateDirectory(string path);

    void MoveFile(string sourcePath, string destinationPath, bool overwrite);

    void CopyFile(string sourcePath, string destinationPath, bool overwrite);

    void DeleteFile(string path);

    void DeleteDirectory(string path, bool recursive);

    Stream OpenRead(string path);

    Stream CreateFile(string path);

    string GetTempDirectory();

    string GetApplicationDataDirectory();

    IReadOnlyList<string> GetLogicalDrives();

    /// <summary>Fully qualified, canonical path. Resolves relative segments and trailing separators.</summary>
    string GetFullPath(string path);

    string Combine(string first, string second);
}

/// <summary>Central safety gate. Every destructive operation must pass through it.</summary>
public interface IPathSafetyValidator
{
    Models.SafetyAssessment Validate(string path, Models.SafetyContext context);

    /// <summary>True when the path is inside a protected system or personal-data location.</summary>
    bool IsProtectedPath(string path);

    /// <summary>Protected roots for the current machine, useful for diagnostics and tests.</summary>
    IReadOnlyList<string> ProtectedRoots { get; }
}

/// <summary>Supplies the declarative cleaner rule catalogue.</summary>
public interface ICleanupRuleProvider
{
    IReadOnlyList<Models.CleanupRule> Rules { get; }

    Models.CleanupRule? Find(string ruleId);

    IReadOnlyList<Models.CleanupRule> ForCategory(string categoryId);
}

/// <summary>Scans the machine and produces candidates. Read-only.</summary>
public interface IScanner
{
    Task<Models.ScanResult> ScanAsync(
        Models.ScanRequest request,
        IProgress<Models.ScanProgress>? progress,
        CancellationToken cancellationToken);
}

/// <summary>Builds plans and executes approved cleanup work.</summary>
public interface ICleanupExecutor
{
    Models.CleanupPlan CreatePlan(Models.ScanResult scan, IEnumerable<string> categoryIds, Models.CleanupMode mode, bool userAuthorized);

    Models.CleanupPlan CreatePlanFromItems(IEnumerable<Models.ScanItem> items, string scanSessionId, Models.CleanupMode mode, bool userAuthorized);

    Task<Models.CleanupResult> ExecuteAsync(
        Models.CleanupPlan plan,
        IProgress<Models.ScanProgress>? progress,
        CancellationToken cancellationToken);
}

/// <summary>Quarantine store: reversible file removal with integrity hashes.</summary>
public interface IQuarantineService
{
    Task<Models.QuarantineItem> QuarantineAsync(Models.ScanItem item, string sessionId, CancellationToken cancellationToken);

    Task<Models.RestoreResult> RestoreAsync(string quarantineId, CancellationToken cancellationToken);

    Task<bool> PurgeAsync(string quarantineId, CancellationToken cancellationToken);

    Task<Models.PurgePlan> EvaluatePurgeAsync(int retentionDays, CancellationToken cancellationToken);

    Task<IReadOnlyList<Models.QuarantineItem>> GetItemsAsync(CancellationToken cancellationToken);
}

/// <summary>Backup &amp; recovery facade used by the recovery page.</summary>
public interface IRecoveryService
{
    Task<IReadOnlyList<Models.QuarantineItem>> GetQuarantineInventoryAsync(CancellationToken cancellationToken);

    Task<Models.RestoreResult> RestoreAsync(string quarantineId, CancellationToken cancellationToken);

    Task<Models.PurgePlan> EvaluateExpiredAsync(CancellationToken cancellationToken);

    Task<int> PurgeExpiredAsync(bool userConfirmed, CancellationToken cancellationToken);

    Task<string> CreateDatabaseBackupAsync(CancellationToken cancellationToken);
}

/// <summary>Append-only audit log.</summary>
public interface IAuditLogger
{
    Task LogAsync(Models.AuditEntry entry, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Models.AuditEntry>> GetRecentAsync(int count, CancellationToken cancellationToken = default);
}

/// <summary>Settings access with persistence and change notification.</summary>
public interface ISettingsService
{
    Models.AppSettings Current { get; }

    Task LoadAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(Models.AppSettings settings, CancellationToken cancellationToken = default);

    event EventHandler<Models.AppSettings>? SettingsChanged;
}
