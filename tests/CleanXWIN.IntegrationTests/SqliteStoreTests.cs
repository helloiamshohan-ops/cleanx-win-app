namespace CleanXWIN.IntegrationTests;

using CleanXWIN.Core.Settings;
using CleanXWIN.Data;
using CleanXWIN.Domain.Models;
using Xunit;

/// <summary>Persistence tests against a throw-away SQLite database in the temp directory.</summary>
public sealed class SqliteStoreTests : IDisposable
{
    private readonly string _directory;
    private readonly SqliteDatabase _database;

    public SqliteStoreTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "cleanxwin-db-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        _database = new SqliteDatabase(Path.Combine(_directory, "test.db"));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, true);
            }
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task DatabaseInitialisesWithSchemaVersionOne()
    {
        Assert.Equal(1, await _database.ReadSchemaVersionAsync());
        Assert.True(await _database.CheckIntegrityAsync());
    }

    [Fact]
    public async Task BackupProducesAReadableCopy()
    {
        var destination = Path.Combine(_directory, "backups");
        var path = await _database.BackupToAsync(destination);

        Assert.True(File.Exists(path));
        var copy = new SqliteDatabase(path);
        Assert.True(await copy.CheckIntegrityAsync());
    }

    [Fact]
    public async Task SettingsRoundTrip()
    {
        var store = new SqliteAppDataStore(_database);
        var settings = new AppSettings { QuarantineRetentionDays = 42, ScanMaxItemsPerCategory = 77 };
        settings.WhitelistedPaths.Add(@"C:\Keep");

        await store.SaveSettingsAsync(settings);
        var loaded = await store.LoadSettingsAsync();

        Assert.NotNull(loaded);
        Assert.Equal(42, loaded!.QuarantineRetentionDays);
        Assert.Equal(77, loaded.ScanMaxItemsPerCategory);
        Assert.Contains(@"C:\Keep", loaded.WhitelistedPaths);
    }

    [Fact]
    public async Task ScanHistoryPersistsSummaryAndItems()
    {
        var store = new SqliteHistoryStore(_database);
        var record = new ScanSessionRecord
        {
            TotalBytes = 12345,
            TotalFiles = 3,
            TotalSkipped = 1,
            CompletedUtc = DateTime.UtcNow,
        };

        var items = new List<ScanItem>
        {
            new() { Path = @"C:\Temp\a.tmp", SizeBytes = 100, CategoryId = "user-temp", RuleId = "user-temp" },
            new() { Path = @"C:\Temp\b.tmp", SizeBytes = 200, CategoryId = "user-temp", RuleId = "user-temp" },
        };

        await store.SaveScanAsync(record, items);

        var recent = await store.GetRecentScansAsync(5);
        Assert.Single(recent);
        Assert.Equal(12345, recent[0].TotalBytes);
        Assert.NotNull(await store.GetLastScanUtcAsync());
    }

    [Fact]
    public async Task CleanupHistoryAggregatesOnlyVerifiedBytes()
    {
        var store = new SqliteHistoryStore(_database);
        var record = new CleanupSessionRecord
        {
            RecoveredBytes = 300,
            FailedBytes = 50,
            Succeeded = 2,
            Failed = 1,
            CompletedUtc = DateTime.UtcNow,
        };

        var operations = new List<CleanupItemResult>
        {
            new() { Path = @"C:\Temp\a.tmp", SizeBytes = 100, CategoryId = "user-temp", Outcome = CleanupItemOutcome.Quarantined },
            new() { Path = @"C:\Temp\b.tmp", SizeBytes = 200, CategoryId = "user-temp", Outcome = CleanupItemOutcome.Quarantined },
            new() { Path = @"C:\Temp\c.tmp", SizeBytes = 50, CategoryId = "windows-temp", Outcome = CleanupItemOutcome.Failed },
        };

        await store.SaveCleanupAsync(record, operations);

        var stats = await store.GetCategoryStatsAsync();
        var userTemp = stats.Single(s => s.CategoryId == "user-temp");
        Assert.Equal(300, userTemp.RecoveredBytes);
        Assert.DoesNotContain(stats, s => s.CategoryId == "windows-temp");
        Assert.Equal(300, await store.GetLifetimeRecoveredBytesAsync());
        Assert.NotNull(await store.GetLastCleanupUtcAsync());
    }

    [Fact]
    public async Task QuarantineStoreTracksState()
    {
        var store = new SqliteQuarantineStore(_database);
        var item = new QuarantineItem
        {
            OriginalPath = @"C:\Temp\a.tmp",
            StoredPath = @"C:\Q\a.tmp",
            SizeBytes = 10,
            Sha256 = "abc123",
            QuarantinedUtc = DateTime.UtcNow.AddDays(-30),
        };

        await store.AddAsync(item);
        var loaded = await store.GetAsync(item.Id);
        Assert.NotNull(loaded);
        Assert.Equal(QuarantineState.Quarantined, loaded!.State);

        loaded.State = QuarantineState.Restored;
        await store.UpdateAsync(loaded);
        Assert.Equal(QuarantineState.Restored, (await store.GetAsync(item.Id))!.State);

        Assert.Empty(await store.GetExpiredAsync(DateTime.UtcNow.AddDays(-7)));
    }

    [Fact]
    public async Task JobStoreCrud()
    {
        var store = new SqliteJobStore(_database);
        var job = new ScheduledJob
        {
            Name = "Nightly",
            Action = JobAction.ApprovedCleanup,
            Kind = ScheduleKind.Daily,
            TimeOfDay = "02:00",
            ApprovedCategoryIds = new List<string> { "user-temp" },
        };

        await store.SaveAsync(job);
        var loaded = await store.GetAsync(job.Id);
        Assert.NotNull(loaded);
        Assert.Equal("Nightly", loaded!.Name);
        Assert.Contains("user-temp", loaded.ApprovedCategoryIds);

        loaded.State = JobState.Paused;
        await store.SaveAsync(loaded);
        Assert.Equal(JobState.Paused, (await store.GetAsync(job.Id))!.State);

        await store.DeleteAsync(job.Id);
        Assert.Null(await store.GetAsync(job.Id));
    }

    [Fact]
    public async Task AuditLogPersistsEntries()
    {
        var store = new SqliteAppDataStore(_database);
        var auditStore = new SqliteQuarantineStore(_database);
        var logger = new CleanXWIN.Core.Audit.AuditLogger(auditStore, new TestPlatformInfo(), new SystemClock());

        await logger.LogAsync(new AuditEntry
        {
            Area = "Cleanup",
            Action = "cleanup",
            Outcome = "Success",
            Subject = "user-temp",
            Detail = "quarantined 2 files",
        });

        var entries = await store.GetAuditLogAsync(10);
        Assert.Single(entries);
        Assert.Equal("cleanup", entries[0].Action);
        Assert.Equal("Success", entries[0].Outcome);
        Assert.Equal("user-temp", entries[0].Subject);
    }

    [Fact]
    public async Task ReportRecordsArePersisted()
    {
        var store = new SqliteAppDataStore(_database);
        await store.SaveReportAsync(new ReportRecord
        {
            Kind = "Cleanup",
            Format = "csv",
            FilePath = @"C:\Reports\a.csv",
            CreatedUtc = DateTime.UtcNow,
        });

        var reports = await store.GetReportsAsync(10);
        Assert.Single(reports);
        Assert.Equal("Cleanup", reports[0].Kind);
    }
}
