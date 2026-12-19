namespace CleanXWIN.IntegrationTests;

using CleanXWIN.Core.Audit;
using CleanXWIN.Core.Paths;
using CleanXWIN.Core.Safety;
using CleanXWIN.Core.Scanning;
using CleanXWIN.Core.Settings;
using CleanXWIN.Data;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using CleanXWIN.Engine;
using Xunit;

/// <summary>
/// Full pipeline tests: scan a synthetic temporary tree, quarantine through SQLite-backed stores,
/// then restore and verify byte-identical recovery. Nothing outside the temp directory is touched.
/// </summary>
public sealed class EndToEndCleanupTests : IDisposable
{
    private readonly string _root;
    private readonly string _tempRoot;
    private readonly TestPlatformInfo _platform;
    private readonly PhysicalFileSystem _fileSystem;
    private readonly SqliteDatabase _database;
    private readonly SqliteDatabase _historyDatabase;

    public EndToEndCleanupTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "cleanxwin-e2e-" + Guid.NewGuid().ToString("N"));
        _tempRoot = Path.Combine(_root, "temp");
        Directory.CreateDirectory(_tempRoot);

        _platform = new TestPlatformInfo();
        _platform.AppDataDirectory = Path.Combine(_root, "appdata");
        _platform.Folders["TEMP"] = _tempRoot;
        _platform.Folders["WINDOWS"] = Path.Combine(_root, "Windows");
        Directory.CreateDirectory(_platform.AppDataDirectory);
        Directory.CreateDirectory(_platform.Folders["WINDOWS"]);

        _fileSystem = new PhysicalFileSystem(_platform);
        _database = new SqliteDatabase(Path.Combine(_root, "cleanxwin.db"));
        _historyDatabase = new SqliteDatabase(Path.Combine(_root, "history.db"));
    }

    public void Dispose()
    {
        _database.Dispose();
        _historyDatabase.Dispose();
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, true);
            }
        }
        catch (IOException)
        {
        }
    }

    private sealed class TestRuleProvider : ICleanupRuleProvider
    {
        private readonly CleanupRule _rule;

        public TestRuleProvider(string root)
        {
            _rule = new CleanupRule
            {
                Id = "e2e-temp",
                CategoryId = "e2e",
                Name = "E2E temp",
                Description = "Temp files for the integration test",
                LocationTemplates = new[] { root },
                IncludePatterns = new[] { "*.tmp" },
                SafetyLevel = SafetyLevel.Safe,
                RecurseSubdirectories = true,
                MinimumAge = TimeSpan.FromDays(1),
                RecoveryPolicy = "Quarantine",
            };
        }

        public IReadOnlyList<CleanupRule> Rules => new[] { _rule };

        public CleanupRule? Find(string ruleId) => ruleId == _rule.Id ? _rule : null;

        public IReadOnlyList<CleanupRule> ForCategory(string categoryId) => new[] { _rule };
    }

    private sealed class TestCategoryCatalog : ICategoryCatalog
    {
        public IReadOnlyList<ScanCategory> CreateCategories() => new List<ScanCategory>
        {
            new() { Id = "e2e", Title = "E2E", Group = "Test", SafetyLevel = SafetyLevel.Safe },
        };

        public IReadOnlyList<PrivacyCategory> CreatePrivacyCategories() => new List<PrivacyCategory>();
    }

    private sealed class TestRecycleBin : IRecycleBinService
    {
        public Task<RecycleBinInfo> QueryAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new RecycleBinInfo { Available = true });

        public Task<bool> EmptyAsync(bool userConfirmed, CancellationToken cancellationToken = default) => Task.FromResult(false);
    }

    private void CreateTempFile(string name, string content, int ageDays = 5)
    {
        var path = Path.Combine(_tempRoot, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-ageDays));
    }

    [Fact]
    public async Task ScanQuarantineRestoreRoundTripPreservesContent()
    {
        CreateTempFile("one.tmp", "alpha", 5);
        CreateTempFile("nested/two.tmp", "beta", 5);
        CreateTempFile("fresh.tmp", "new", 0);
        CreateTempFile("keep.txt", "not a temp file", 5);

        var settings = new TestSettingsService();
        var rules = new TestRuleProvider(_tempRoot);
        var validator = new DefaultPathSafetyValidator(_fileSystem, _platform);
        var clock = new SystemClock();
        var audit = new NullAuditLogger();

        var scanner = new SmartScanner(rules, new TestCategoryCatalog(), _fileSystem, validator,
            new TemplateExpander(_fileSystem, _platform), _platform, clock, settings, new TestRecycleBin());

        var progress = new Progress<ScanProgress>();
        var scan = await scanner.ScanAsync(new ScanRequest { CategoryIds = new[] { "e2e" } }, progress, CancellationToken.None);

        var category = scan.FindCategory("e2e");
        Assert.NotNull(category);
        Assert.Equal(2, category!.FilesFound);
        Assert.Equal(1, scan.TotalSkipped);

        var quarantineStore = new SqliteQuarantineStore(_database);
        var quarantine = new QuarantineService(_fileSystem, quarantineStore, new Sha256Hasher(_fileSystem), clock, audit);

        var executor = new CleanupExecutor(rules, validator, _fileSystem, quarantine,
            new TemplateExpander(_fileSystem, _platform), clock, settings, audit);

        var plan = executor.CreatePlan(scan, new[] { "e2e" }, CleanupMode.Quarantine, true);
        Assert.Equal(2, plan.Items.Count);

        var result = await executor.ExecuteAsync(plan, progress, CancellationToken.None);

        Assert.Equal(2, result.Results.Count);
        Assert.All(result.Results, r => Assert.Equal(CleanupItemOutcome.Quarantined, r.Outcome));
        Assert.True(result.RecoveredBytes > 0);
        Assert.False(File.Exists(Path.Combine(_tempRoot, "one.tmp")));
        Assert.False(File.Exists(Path.Combine(_tempRoot, "nested", "two.tmp")));
        Assert.True(File.Exists(Path.Combine(_tempRoot, "fresh.tmp")));
        Assert.True(File.Exists(Path.Combine(_tempRoot, "keep.txt")));

        var stored = await quarantine.GetItemsAsync(CancellationToken.None);
        Assert.Equal(2, stored.Count);

        var record = stored.Single(i => i.OriginalPath.EndsWith("one.tmp", StringComparison.OrdinalIgnoreCase));
        var restore = await quarantine.RestoreAsync(record.Id, CancellationToken.None);

        Assert.True(restore.Success, restore.Message);
        Assert.Equal("alpha", await File.ReadAllTextAsync(Path.Combine(_tempRoot, "one.tmp")));
        Assert.Equal(QuarantineState.Restored, (await quarantineStore.GetAsync(record.Id))!.State);

        var history = new SqliteHistoryStore(_historyDatabase);
        await history.SaveCleanupAsync(new CleanupSessionRecord
        {
            RecoveredBytes = result.RecoveredBytes,
            Succeeded = result.Results.Count,
            CompletedUtc = clock.UtcNow,
            Mode = CleanupMode.Quarantine,
        }, result.Results);

        Assert.True(await history.GetLifetimeRecoveredBytesAsync() > 0);
    }

    [Fact]
    public async Task RestoreFailsWhenQuarantinedContentWasTampered()
    {
        CreateTempFile("tamper.tmp", "original", 5);

        var settings = new TestSettingsService();
        var rules = new TestRuleProvider(_tempRoot);
        var validator = new DefaultPathSafetyValidator(_fileSystem, _platform);
        var clock = new SystemClock();
        var store = new SqliteQuarantineStore(_database);
        var quarantine = new QuarantineService(_fileSystem, store, new Sha256Hasher(_fileSystem), clock, new NullAuditLogger());

        var item = new QuarantineItem
        {
            OriginalPath = Path.Combine(_tempRoot, "tamper.tmp"),
            StoredPath = string.Empty,
        };

        await File.WriteAllTextAsync(item.OriginalPath, "original");
        var record = await quarantine.QuarantineAsync(
            new ScanItem { Path = item.OriginalPath, RuleId = "e2e-temp", CategoryId = "e2e" },
            "session",
            CancellationToken.None);

        await File.AppendAllTextAsync(record.StoredPath, "tampered");
        var restore = await quarantine.RestoreAsync(record.Id, CancellationToken.None);

        Assert.False(restore.Success);
        Assert.Contains("hash", restore.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(record.OriginalPath));
    }

    [Fact]
    public async Task PurgePlanOnlyListsExpiredItems()
    {
        CreateTempFile("expired.tmp", "x", 5);

        var store = new SqliteQuarantineStore(_database);
        var quarantine = new QuarantineService(_fileSystem, store, new Sha256Hasher(_fileSystem), new SystemClock(), new NullAuditLogger());

        var old = await quarantine.QuarantineAsync(
            new ScanItem { Path = Path.Combine(_tempRoot, "expired.tmp"), RuleId = "e2e-temp", CategoryId = "e2e" },
            "session",
            CancellationToken.None);

        var plan = await quarantine.EvaluatePurgeAsync(0, CancellationToken.None);
        Assert.Single(plan.Items);
        Assert.Equal(old.Id, plan.Items[0].Id);
    }

    [Fact]
    public async Task AuditTrailRecordsQuarantineAndRestore()
    {
        CreateTempFile("audit.tmp", "data", 5);

        var auditStore = new SqliteAppDataStore(_database);
        var audit = new AuditLogger(auditStore, _platform, new SystemClock());
        var store = new SqliteQuarantineStore(_database);
        var quarantine = new QuarantineService(_fileSystem, store, new Sha256Hasher(_fileSystem), new SystemClock(), audit);

        var record = await quarantine.QuarantineAsync(
            new ScanItem { Path = Path.Combine(_tempRoot, "audit.tmp"), RuleId = "e2e-temp", CategoryId = "e2e" },
            "session",
            CancellationToken.None);

        await quarantine.RestoreAsync(record.Id, CancellationToken.None);

        var entries = await auditStore.GetAuditLogAsync(20);
        Assert.Contains(entries, e => e.Action.Contains("quarantine", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(entries, e => e.Action.Contains("restore", StringComparison.OrdinalIgnoreCase));
    }
}
