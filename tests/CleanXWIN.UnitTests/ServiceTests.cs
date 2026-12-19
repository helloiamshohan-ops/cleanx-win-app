namespace CleanXWIN.UnitTests;

using CleanXWIN.Core.Reporting;
using CleanXWIN.Core.Settings;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using CleanXWIN.Modules.Automation;
using CleanXWIN.Modules.Optimizer;
using CleanXWIN.Modules.Startup;
using CleanXWIN.Shared;
using Xunit;

public sealed class DashboardServiceTests
{
    private static DashboardService Create(
        TestSystemInfoService systemInfo,
        TestScanHistoryStore? scans = null,
        TestCleanupHistoryStore? cleanups = null,
        TestQuarantineStore? quarantine = null)
    {
        return new DashboardService(
            systemInfo,
            scans ?? new TestScanHistoryStore(),
            cleanups ?? new TestCleanupHistoryStore(),
            quarantine ?? new TestQuarantineStore(),
            new TestSettingsService(),
            new SystemClock());
    }

    [Fact]
    public async Task HealthScoreDropsWhenDiskIsFull()
    {
        var info = new TestSystemInfoService();
        info.Snapshot = new SystemSnapshot
        {
            MemoryLoadPercent = 40,
            Disks = new List<DiskInfo>
            {
                new() { Name = "C:\\", IsReady = true, TotalBytes = 1000, FreeBytes = 20 },
            },
        };

        var snapshot = await Create(info).GetSnapshotAsync();
        Assert.True(snapshot.HealthScore < 70);
    }

    [Fact]
    public async Task SnapshotReportsRecordedHistory()
    {
        var scans = new TestScanHistoryStore();
        await scans.SaveScanAsync(new ScanSessionRecord { CompletedUtc = DateTime.UtcNow.AddHours(-1) }, Array.Empty<ScanItem>());

        var cleanups = new TestCleanupHistoryStore();
        await cleanups.SaveCleanupAsync(new CleanupSessionRecord { CompletedUtc = DateTime.UtcNow.AddMinutes(-5), RecoveredBytes = 4096 },
            new List<CleanupItemResult>());

        var quarantine = new TestQuarantineStore();
        await quarantine.AddAsync(new QuarantineItem { OriginalPath = @"C:\x.tmp", StoredPath = @"C:\q\x", SizeBytes = 2048, Sha256 = "abc" });

        var snapshot = await Create(new TestSystemInfoService(), scans, cleanups, quarantine).GetSnapshotAsync();

        Assert.Equal(4096, snapshot.LifetimeRecoveredBytes);
        Assert.Equal(1, snapshot.QuarantinedItems);
        Assert.NotNull(snapshot.LastScanUtc);
        Assert.NotNull(snapshot.LastCleanupUtc);
        Assert.NotEmpty(snapshot.Highlights);
    }

    [Fact]
    public async Task NeverScannedPenalisesHealthScore()
    {
        var snapshot = await Create(new TestSystemInfoService()).GetSnapshotAsync();
        Assert.True(snapshot.HealthScore <= 80);
    }
}

public sealed class ReportServiceTests
{
    [Fact]
    public async Task CleanupReportNeverCountsFailuresAsRecovered()
    {
        var cleanups = new TestCleanupHistoryStore();
        await cleanups.SaveCleanupAsync(new CleanupSessionRecord
        {
            RecoveredBytes = 1000,
            FailedBytes = 500,
            SkippedBytes = 250,
            Succeeded = 1,
            Failed = 1,
            Skipped = 1,
            CompletedUtc = DateTime.UtcNow,
        }, new List<CleanupItemResult>());

        var service = new ReportService(cleanups, new TestScanHistoryStore(), new FakeAppDataStore(), new SystemClock());
        var document = await service.BuildCleanupReportAsync(null);

        var recoveredRow = document.Rows.Single(r => r.Category == "Recovered");
        Assert.Equal(1000, recoveredRow.Bytes);
        Assert.Equal(1, recoveredRow.Count);
        Assert.Contains(document.Rows, r => r.Category == "Failed" && r.Bytes == 500);
        Assert.Contains("Recovered 1000 B", document.Summary);
    }

    [Fact]
    public async Task ExportWritesCsvAndHtmlFiles()
    {
        var service = new ReportService(new TestCleanupHistoryStore(), new TestScanHistoryStore(), new FakeAppDataStore(), new SystemClock());
        var document = new ReportDocument { Title = "Test", Kind = "Cleanup", Summary = "Summary" };
        document.Rows.Add(new ReportRow { Category = "Recovered", Description = "ok", Bytes = 10, Count = 1, Outcome = "Success" });

        var directory = Path.Combine(Path.GetTempPath(), "cleanxwin-reports-" + Guid.NewGuid().ToString("N"));
        try
        {
            var csv = await service.ExportAsync(document, "csv", directory);
            var html = await service.ExportAsync(document, "html", directory);

            Assert.True(File.Exists(csv.FilePath));
            Assert.True(File.Exists(html.FilePath));
            Assert.Contains("\"Recovered\"", await File.ReadAllTextAsync(csv.FilePath));
            Assert.Contains("<html", await File.ReadAllTextAsync(html.FilePath));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Fact]
    public async Task UnsupportedFormatIsRejected()
    {
        var service = new ReportService(new TestCleanupHistoryStore(), new TestScanHistoryStore(), new FakeAppDataStore(), new SystemClock());
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.ExportAsync(new ReportDocument(), "pdf", Path.GetTempPath()));
    }
}

public sealed class AutomationValidationTests
{
    [Fact]
    public void CleanupJobMustApproveCategories()
    {
        var job = new ScheduledJob { Action = JobAction.ApprovedCleanup, Name = "x" };
        var problems = AutomationJobRunner.Validate(job);
        Assert.Contains(problems, p => p.Contains("at least one category", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void InvalidTimeIsRejected()
    {
        var job = new ScheduledJob { Name = "x", TimeOfDay = "27:99" };
        Assert.Contains(AutomationJobRunner.Validate(job), p => p.Contains("HH:mm", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true, true, 0, 2)]
    [InlineData(true, false, 2, 1)]
    [InlineData(true, false, 0, 0)]
    [InlineData(false, true, 0, 2)]
    public void RunResultMapsToProcessExitCode(bool jobFound, bool skipped, int failures, int expected) =>
        Assert.Equal(expected, new AutomationRunResult
        {
            JobFound = jobFound,
            Skipped = skipped && jobFound,
            Failures = failures,
        }.ExitCode);

    [Fact]
    public void ValidJobHasNoProblems()
    {
        var job = new ScheduledJob
        {
            Name = "Nightly",
            Kind = ScheduleKind.Daily,
            Action = JobAction.ApprovedCleanup,
            ApprovedCategoryIds = new List<string> { "user-temp" },
            TimeOfDay = "03:30",
        };

        Assert.Empty(AutomationJobRunner.Validate(job));
    }
}

public sealed class OptimizerRecommendationTests
{
    private sealed class FakeOptimizer : ISystemOptimizerService
    {
        public OptimizerReport Report { get; set; } = new() { StorageSenseEnabled = false, PowerPlanName = "Balanced" };

        public Task<OptimizerReport> GetReportAsync(CancellationToken cancellationToken = default) => Task.FromResult(Report);

        public Task<bool> TrySetStorageSenseEnabledAsync(bool enabled, CancellationToken cancellationToken = default) => Task.FromResult(true);
    }

    [Fact]
    public async Task StorageSenseRecommendationIsOfferedWhenDisabled()
    {
        var service = new OptimizerRecommendationService(new FakeOptimizer());
        var (_, recommendations) = await service.AnalyzeAsync();
        Assert.Contains(recommendations, r => r.Title.Contains("Storage Sense", StringComparison.Ordinal) && r.CanApplyInApp);
    }

    [Fact]
    public async Task NoRecommendationDisablesSecurityOrUpdates()
    {
        var service = new OptimizerRecommendationService(new FakeOptimizer());
        var (_, recommendations) = await service.AnalyzeAsync();
        foreach (var recommendation in recommendations)
        {
            Assert.DoesNotContain("disable windows defender", recommendation.Title, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("disable windows update", recommendation.Title, StringComparison.OrdinalIgnoreCase);
        }
    }
}

public sealed class StartupAnalysisTests
{
    private sealed class FakeInventory : IStartupInventoryService
    {
        public List<StartupEntry> Entries { get; } = new();

        public Task<IReadOnlyList<StartupEntry>> GetEntriesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<StartupEntry>>(Entries);

        public Task<bool> SetEnabledAsync(StartupToggleRequest request, CancellationToken cancellationToken = default) => Task.FromResult(true);
    }

    [Fact]
    public async Task DuplicateCommandsAreReported()
    {
        var inventory = new FakeInventory();
        inventory.Entries.Add(new StartupEntry { Id = "1", Name = "App", Command = @"C:\app.exe" });
        inventory.Entries.Add(new StartupEntry { Id = "2", Name = "App2", Command = @"C:\app.exe" });

        var report = await new StartupAnalysisService(inventory).AnalyzeAsync();
        Assert.Contains(report.Insights, i => i.Title.Contains("Duplicate", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReviewEntriesAreSurfaced()
    {
        var inventory = new FakeInventory();
        inventory.Entries.Add(new StartupEntry { Id = "1", Name = "Ghost", Command = @"C:\missing.exe", RequiresReview = true, ReviewReason = "Missing target" });

        var report = await new StartupAnalysisService(inventory).AnalyzeAsync();
        Assert.Contains(report.Insights, i => i.Title.StartsWith("Needs review", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CleanInventoryProducesNoIssueInsight()
    {
        var report = await new StartupAnalysisService(new FakeInventory()).AnalyzeAsync();
        Assert.Contains(report.Insights, i => i.Title == "No issues detected");
    }
}

/// <summary>App data store used by report tests.</summary>
public sealed class FakeAppDataStore : IAppDataStore
{
    public List<ReportRecord> Reports { get; } = new();

    public Task<AppSettings?> LoadSettingsAsync(CancellationToken cancellationToken = default) => Task.FromResult<AppSettings?>(null);

    public Task SaveSettingsAsync(AppSettings settings, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task SaveReportAsync(ReportRecord record, CancellationToken cancellationToken = default)
    {
        Reports.Add(record);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<ReportRecord>> GetReportsAsync(int count, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ReportRecord>>(Reports.Take(count).ToList());

    public Task<IReadOnlyList<AuditEntry>> GetAuditLogAsync(int count, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AuditEntry>>(Array.Empty<AuditEntry>());

    public Task<string> CreateBackupAsync(string destinationDirectory, CancellationToken cancellationToken = default) =>
        Task.FromResult(Path.Combine(destinationDirectory, "backup.db"));

    public Task<bool> CheckIntegrityAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

    public Task<int> GetSchemaVersionAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
}

public sealed class SettingsServiceTests
{
    [Fact]
    public async Task SettingsRoundTripThroughStore()
    {
        var store = new FakeAppDataStore();
        var service = new SettingsService(store);
        await service.LoadAsync();

        var settings = service.Current.Clone();
        settings.QuarantineRetentionDays = 11;
        settings.WhitelistedPaths.Add(@"C:\Projects");

        await service.SaveAsync(settings);
        Assert.Equal(11, service.Current.QuarantineRetentionDays);
        Assert.Contains(@"C:\Projects", service.Current.WhitelistedPaths);
    }

    [Fact]
    public void CloneCreatesIndependentLists()
    {
        var original = new AppSettings();
        original.WhitelistedPaths.Add(@"C:\A");
        var clone = original.Clone();
        clone.WhitelistedPaths.Add(@"C:\B");

        Assert.Single(original.WhitelistedPaths);
        Assert.Equal(2, clone.WhitelistedPaths.Count);
    }
}
