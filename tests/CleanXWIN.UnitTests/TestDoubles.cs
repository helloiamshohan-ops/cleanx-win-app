namespace CleanXWIN.UnitTests;

using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>Platform stub with controllable known folders and elevation.</summary>
public sealed class TestPlatformInfo : IPlatformInfo
{
    public Dictionary<string, string> Folders { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int WindowsBuild { get; set; } = 22631;

    public bool IsWindows { get; set; } = true;

    public bool IsElevated { get; set; }

    public string MachineName { get; set; } = "TEST-PC";

    public string AppDataDirectory { get; set; } = Path.Combine(Path.GetTempPath(), "CleanXWIN-tests-" + Guid.NewGuid().ToString("N"));

    public string ExpandEnvironmentVariables(string value) => Environment.ExpandEnvironmentVariables(value ?? string.Empty);

    public string? GetKnownFolder(string key) => Folders.TryGetValue(key, out var value) ? value : null;
}

/// <summary>Settings service held in memory.</summary>
public sealed class TestSettingsService : ISettingsService
{
    private AppSettings _current = new();

    public AppSettings Current => _current;

    public event EventHandler<AppSettings>? SettingsChanged;

    public Task LoadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        _current = settings;
        SettingsChanged?.Invoke(this, _current);
        return Task.CompletedTask;
    }

    /// <summary>Replaces the current settings.</summary>
    public void Set(AppSettings settings) => _current = settings;
}

/// <summary>Scan history held in memory.</summary>
public sealed class TestScanHistoryStore : IScanHistoryStore
{
    public List<ScanSessionRecord> Sessions { get; } = new();

    public Task SaveScanAsync(ScanSessionRecord record, IReadOnlyList<ScanItem> items, CancellationToken cancellationToken = default)
    {
        Sessions.Add(record);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<ScanSessionRecord>> GetRecentScansAsync(int count, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ScanSessionRecord>>(Sessions.OrderByDescending(s => s.CompletedUtc).Take(count).ToList());

    public Task<DateTime?> GetLastScanUtcAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Sessions.Count == 0 ? (DateTime?)null : Sessions.Max(s => s.CompletedUtc));
}

/// <summary>Cleanup history held in memory.</summary>
public sealed class TestCleanupHistoryStore : ICleanupHistoryStore
{
    public List<CleanupSessionRecord> Sessions { get; } = new();

    public List<CleanupItemResult> Operations { get; } = new();

    public Task SaveCleanupAsync(CleanupSessionRecord record, IReadOnlyList<CleanupItemResult> operations, CancellationToken cancellationToken = default)
    {
        Sessions.Add(record);
        Operations.AddRange(operations);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<CleanupSessionRecord>> GetRecentCleanupsAsync(int count, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<CleanupSessionRecord>>(Sessions.OrderByDescending(s => s.CompletedUtc).Take(count).ToList());

    public Task<IReadOnlyList<CleanupStatRow>> GetCategoryStatsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<CleanupStatRow>>(Operations
            .Where(o => o.Outcome is CleanupItemOutcome.Quarantined or CleanupItemOutcome.Deleted)
            .GroupBy(o => o.CategoryId)
            .Select(g => new CleanupStatRow
            {
                CategoryId = g.Key,
                RecoveredBytes = g.Sum(o => o.SizeBytes),
                Operations = g.Count(),
                LastOperationUtc = DateTime.UtcNow,
            })
            .ToList());

    public Task<DateTime?> GetLastCleanupUtcAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Sessions.Count == 0 ? (DateTime?)null : Sessions.Max(s => s.CompletedUtc));

    public Task<long> GetLifetimeRecoveredBytesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(Sessions.Sum(s => s.RecoveredBytes));
}

/// <summary>Quarantine store held in memory.</summary>
public sealed class TestQuarantineStore : IQuarantineStore
{
    public List<QuarantineItem> Items { get; } = new();

    public Task AddAsync(QuarantineItem item, CancellationToken cancellationToken = default)
    {
        Items.Add(item);
        return Task.CompletedTask;
    }

    public Task UpdateAsync(QuarantineItem item, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<QuarantineItem?> GetAsync(string id, CancellationToken cancellationToken = default) =>
        Task.FromResult(Items.FirstOrDefault(i => i.Id == id));

    public Task<IReadOnlyList<QuarantineItem>> GetAllAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<QuarantineItem>>(Items.ToList());

    public Task<IReadOnlyList<QuarantineItem>> GetExpiredAsync(DateTime olderThanUtc, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<QuarantineItem>>(Items
            .Where(i => i.State == QuarantineState.Quarantined && i.QuarantinedUtc < olderThanUtc)
            .ToList());
}

/// <summary>Audit store that records entries.</summary>
public sealed class TestAuditStore : IAuditStore
{
    public List<AuditEntry> Entries { get; } = new();

    public Task AppendAsync(AuditEntry entry, CancellationToken cancellationToken = default)
    {
        Entries.Add(entry);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<AuditEntry>> GetRecentAsync(int count, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AuditEntry>>(Entries.Take(count).ToList());
}

/// <summary>System information stub.</summary>
public sealed class TestSystemInfoService : ISystemInfoService
{
    public SystemSnapshot Snapshot { get; set; } = new()
    {
        OperatingSystem = "Windows 11",
        OsVersion = "10.0.22631",
        WindowsBuild = 22631,
        Edition = "Windows 11 Pro",
        MachineName = "TEST-PC",
        CpuName = "Test CPU",
        CpuCores = 8,
        CpuLogicalProcessors = 16,
        TotalPhysicalMemoryBytes = 16UL * 1024 * 1024 * 1024,
        AvailablePhysicalMemoryBytes = 8UL * 1024 * 1024 * 1024,
        MemoryLoadPercent = 50,
        Architecture = "X64",
        Disks = new List<DiskInfo>
        {
            new() { Name = "C:\\", TotalBytes = 500L * 1024 * 1024 * 1024, FreeBytes = 100L * 1024 * 1024 * 1024, FileSystem = "NTFS", IsReady = true },
        },
    };

    public Task<SystemSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default) => Task.FromResult(Snapshot);
}
