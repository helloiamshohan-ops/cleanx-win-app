namespace CleanXWIN.SecurityTests;

using CleanXWIN.Core.Audit;
using CleanXWIN.Core.Paths;
using CleanXWIN.Core.Rules;
using CleanXWIN.Core.Safety;
using CleanXWIN.Core.Scanning;
using CleanXWIN.Core.Settings;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using CleanXWIN.Engine;
using Xunit;

/// <summary>
/// Security tests for the central safety engine. They run against isolated temporary directories
/// and never touch real system locations.
/// </summary>
public sealed class SafetyEngineTests : IDisposable
{
    private readonly string _root;
    private readonly TestPlatformInfo _platform;
    private readonly PhysicalFileSystem _fileSystem;
    private readonly DefaultPathSafetyValidator _validator;

    public SafetyEngineTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "cleanxwin-security-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);

        _platform = new TestPlatformInfo();
        _platform.Folders["TEMP"] = Path.Combine(_root, "temp");
        _platform.Folders["WINDOWS"] = Path.Combine(_root, "Windows");
        _platform.Folders["SYSTEM32"] = Path.Combine(_root, "Windows", "System32");
        _platform.Folders["PROGRAMFILES"] = Path.Combine(_root, "Program Files");
        _platform.Folders["USERPROFILE"] = Path.Combine(_root, "Users", "Test");
        _platform.Folders["ROAMINGAPPDATA"] = Path.Combine(_root, "Users", "Test", "AppData", "Roaming");

        foreach (var folder in _platform.Folders.Values)
        {
            Directory.CreateDirectory(folder);
        }

        foreach (var protectedFolder in new[] { "Documents", "Desktop", "Pictures" })
        {
            Directory.CreateDirectory(Path.Combine(_platform.Folders["USERPROFILE"], protectedFolder));
        }

        _fileSystem = new PhysicalFileSystem(_platform);
        _validator = new DefaultPathSafetyValidator(_fileSystem, _platform);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, true);
            }
        }
        catch (IOException)
        {
            // Best effort cleanup.
        }
    }

    private CleanupRule TempRule(TimeSpan? minAge = null, string[]? extensions = null, string[]? patterns = null) => new()
    {
        Id = "test-temp",
        CategoryId = "test",
        Name = "Test temp rule",
        Description = "Test only",
        LocationTemplates = new[] { _platform.Folders["TEMP"] },
        IncludePatterns = patterns ?? new[] { "*.tmp" },
        AllowedExtensions = extensions ?? Array.Empty<string>(),
        MinimumAge = minAge,
        SafetyLevel = SafetyLevel.Safe,
        RecurseSubdirectories = true,
    };

    private SafetyContext Context(CleanupRule rule, bool authorized = true, IReadOnlyList<string>? whitelist = null, bool automated = false) => new()
    {
        Rule = rule,
        AllowedRoots = rule.LocationTemplates,
        WhitelistedPaths = whitelist ?? Array.Empty<string>(),
        IsAutomatedRun = automated,
        UserAuthorized = authorized,
    };

    private string CreateFile(string relativePath, int ageDays = 5)
    {
        var path = Path.Combine(_platform.Folders["TEMP"], relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "content");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-ageDays));
        return path;
    }

    [Fact]
    public void AllowedTemporaryFilePasses()
    {
        var path = CreateFile("a.tmp");
        var assessment = _validator.Validate(path, Context(TempRule()));
        Assert.True(assessment.IsAllowed, assessment.Explanation);
    }

    [Fact]
    public void RelativePathIsRejected()
    {
        var assessment = _validator.Validate("a.tmp", Context(TempRule()));
        Assert.False(assessment.IsAllowed);
    }

    [Fact]
    public void TraversalOutsideRuleLocationIsRejected()
    {
        var escape = Path.Combine(_platform.Folders["TEMP"], "..", "..", "Windows", "System32", "kernel32.dll");
        var assessment = _validator.Validate(escape, Context(TempRule()));
        Assert.False(assessment.IsAllowed);
        Assert.Contains(assessment.Violations, v => v.Contains("not-within-rule-location", StringComparison.Ordinal) || v.Contains("protected-path", StringComparison.Ordinal));
    }

    [Fact]
    public void ProtectedWindowsFolderIsRejected()
    {
        var path = Path.Combine(_platform.Folders["SYSTEM32"], "evil.tmp");
        Directory.CreateDirectory(_platform.Folders["SYSTEM32"]);
        File.WriteAllText(path, "x");

        var rule = new CleanupRule
        {
            Id = "test-system32",
            CategoryId = "test",
            Name = "bad rule",
            Description = "targets system32",
            LocationTemplates = new[] { _platform.Folders["SYSTEM32"] },
            IncludePatterns = new[] { "*.tmp" },
            SafetyLevel = SafetyLevel.Safe,
        };

        var assessment = _validator.Validate(path, Context(rule));
        Assert.False(assessment.IsAllowed);
        Assert.Equal(SkipReason.ProtectedPath, assessment.Reason);
    }

    [Fact]
    public void UserDocumentIsRejectedEvenWithMatchingRule()
    {
        var documents = Path.Combine(_platform.Folders["USERPROFILE"], "Documents");
        var path = Path.Combine(documents, "thesis.tmp");
        File.WriteAllText(path, "x");

        var rule = new CleanupRule
        {
            Id = "test-documents",
            CategoryId = "test",
            Name = "bad rule",
            Description = "targets documents",
            LocationTemplates = new[] { documents },
            IncludePatterns = new[] { "*.tmp" },
            SafetyLevel = SafetyLevel.Safe,
        };

        Assert.False(_validator.Validate(path, Context(rule)).IsAllowed);
    }

    [Fact]
    public void RoamingAppDataIsProtected()
    {
        var roaming = _platform.Folders["ROAMINGAPPDATA"];
        var path = Path.Combine(roaming, "settings.tmp");
        File.WriteAllText(path, "x");

        var rule = new CleanupRule
        {
            Id = "test-roaming",
            CategoryId = "test",
            Name = "bad rule",
            Description = "targets roaming",
            LocationTemplates = new[] { roaming },
            IncludePatterns = new[] { "*.tmp" },
            SafetyLevel = SafetyLevel.Safe,
        };

        Assert.False(_validator.Validate(path, Context(rule)).IsAllowed);
    }

    [Fact]
    public void ExtensionNotAllowedIsRejected()
    {
        var path = CreateFile("data.bin");
        var assessment = _validator.Validate(path, Context(TempRule()));
        Assert.False(assessment.IsAllowed);
        Assert.Equal(SkipReason.PatternNotAllowed, assessment.Reason);
    }

    [Fact]
    public void ExecutableContentIsRejectedUnlessExplicitlyAllowed()
    {
        var path = CreateFile("payload.exe");
        var rule = TempRule(patterns: new[] { "*" });
        var assessment = _validator.Validate(path, Context(rule));
        Assert.False(assessment.IsAllowed);
    }

    [Fact]
    public void TooNewFileIsRejectedByMinimumAge()
    {
        var path = CreateFile("fresh.tmp", ageDays: 0);
        var assessment = _validator.Validate(path, Context(TempRule(TimeSpan.FromDays(1))));
        Assert.False(assessment.IsAllowed);
        Assert.Equal(SkipReason.TooNew, assessment.Reason);
    }

    [Fact]
    public void WhitelistedPathIsRejected()
    {
        var path = CreateFile("keep.tmp");
        var assessment = _validator.Validate(path, Context(TempRule(), whitelist: new[] { _platform.Folders["TEMP"] }));
        Assert.False(assessment.IsAllowed);
        Assert.Equal(SkipReason.Excluded, assessment.Reason);
    }

    [Fact]
    public void MissingFileIsRejected()
    {
        var path = Path.Combine(_platform.Folders["TEMP"], "ghost.tmp");
        Assert.False(_validator.Validate(path, Context(TempRule())).IsAllowed);
    }

    [Fact]
    public void DirectoryTargetIsRejected()
    {
        var directory = Path.Combine(_platform.Folders["TEMP"], "folder.tmp");
        Directory.CreateDirectory(directory);
        Assert.False(_validator.Validate(directory, Context(TempRule())).IsAllowed);
    }

    [Fact]
    public void AutomatedRunRejectsInteractiveOnlyRules()
    {
        var path = CreateFile("thumb.tmp");
        var rule = new CleanupRule
        {
            Id = "test-interactive",
            CategoryId = "test",
            Name = "interactive only",
            Description = "x",
            LocationTemplates = new[] { _platform.Folders["TEMP"] },
            IncludePatterns = new[] { "*.tmp" },
            RequiresInteractiveApproval = true,
            SafetyLevel = SafetyLevel.Caution,
        };

        var assessment = _validator.Validate(path, Context(rule, automated: true));
        Assert.False(assessment.IsAllowed);
    }

    [Fact]
    public void UnauthorizedContextIsRejected()
    {
        var path = CreateFile("a.tmp");
        var assessment = _validator.Validate(path, Context(TempRule(), authorized: false));
        Assert.False(assessment.IsAllowed);
        Assert.Contains("not-authorized", assessment.Violations);
    }

    [Fact]
    public void MeasurementDoesNotRequireAuthorization()
    {
        var path = CreateFile("measure.tmp");
        var rule = TempRule();

        var measurement = new SafetyContext
        {
            Rule = rule,
            AllowedRoots = rule.LocationTemplates,
            UserAuthorized = false,
            IsReadOnlyMeasurement = true,
        };

        var execution = new SafetyContext
        {
            Rule = rule,
            AllowedRoots = rule.LocationTemplates,
            UserAuthorized = false,
            IsReadOnlyMeasurement = false,
        };

        Assert.True(_validator.Validate(path, measurement).IsAllowed);
        Assert.False(_validator.Validate(path, execution).IsAllowed);
    }

    [Fact]
    public void ReparsePointIsRejectedOrSkipped()
    {
        var target = Path.Combine(_platform.Folders["TEMP"], "target");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "real.tmp"), "x");

        var link = Path.Combine(_platform.Folders["TEMP"], "link.tmp");
        try
        {
            File.CreateSymbolicLink(link, Path.Combine(target, "real.tmp"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            // Creating links requires privileges in some environments; the enumeration guard covers it there.
            return;
        }

        var assessment = _validator.Validate(link, Context(TempRule()));
        Assert.False(assessment.IsAllowed);
        Assert.Equal(SkipReason.ReparsePoint, assessment.Reason);
    }

    [Fact]
    public void EnumerationNeverTraversesReparsePoints()
    {
        var outside = Path.Combine(_root, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "secret.tmp"), "x");

        var temp = _platform.Folders["TEMP"];
        var linkDirectory = Path.Combine(temp, "junction-like");
        try
        {
            Directory.CreateSymbolicLink(linkDirectory, outside);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return;
        }

        var files = _fileSystem.EnumerateFiles(temp, true).ToList();
        Assert.DoesNotContain(files, f => f.EndsWith("secret.tmp", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ProtectedRootsAreReported()
    {
        Assert.Contains(_validator.ProtectedRoots, p => p.Contains("System32", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(_validator.ProtectedRoots, p => p.Contains("Program Files", StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Executor-level security tests.</summary>
public sealed class CleanupExecutorSecurityTests : IDisposable
{
    private readonly string _root;
    private readonly TestPlatformInfo _platform;
    private readonly PhysicalFileSystem _fileSystem;

    public CleanupExecutorSecurityTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "cleanxwin-exec-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _platform = new TestPlatformInfo();
        _platform.Folders["TEMP"] = _root;
        _fileSystem = new PhysicalFileSystem(_platform);
    }

    public void Dispose()
    {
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

    private CleanupExecutor CreateExecutor(ICleanupRuleProvider rules, IQuarantineService quarantine) =>
        new(rules, new DefaultPathSafetyValidator(_fileSystem, _platform), _fileSystem, quarantine,
            new TemplateExpander(_fileSystem, _platform), new SystemClock(), new TestSettingsService(), new NullAuditLogger());

    private sealed class SingleRuleProvider : ICleanupRuleProvider
    {
        private readonly CleanupRule _rule;

        public SingleRuleProvider(CleanupRule rule) => _rule = rule;

        public IReadOnlyList<CleanupRule> Rules => new[] { _rule };

        public CleanupRule? Find(string ruleId) => ruleId == _rule.Id ? _rule : null;

        public IReadOnlyList<CleanupRule> ForCategory(string categoryId) => new[] { _rule };
    }

    private sealed class NullQuarantine : IQuarantineService
    {
        public Task<QuarantineItem> QuarantineAsync(ScanItem item, string sessionId, CancellationToken cancellationToken)
        {
            File.Delete(item.Path);
            return Task.FromResult(new QuarantineItem { Id = Guid.NewGuid().ToString("N"), OriginalPath = item.Path });
        }

        public Task<RestoreResult> RestoreAsync(string quarantineId, CancellationToken cancellationToken) =>
            Task.FromResult(new RestoreResult { QuarantineId = quarantineId, Success = false });

        public Task<bool> PurgeAsync(string quarantineId, CancellationToken cancellationToken) => Task.FromResult(false);

        public Task<PurgePlan> EvaluatePurgeAsync(int retentionDays, CancellationToken cancellationToken) => Task.FromResult(new PurgePlan());

        public Task<IReadOnlyList<QuarantineItem>> GetItemsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<QuarantineItem>>(Array.Empty<QuarantineItem>());
    }

    private CleanupRule Rule() => new()
    {
        Id = "exec-temp",
        CategoryId = "test",
        Name = "exec temp",
        Description = "test",
        LocationTemplates = new[] { _root },
        IncludePatterns = new[] { "*.tmp" },
        SafetyLevel = SafetyLevel.Safe,
        RecurseSubdirectories = false,
    };

    [Fact]
    public async Task UnauthorizedPlanIsRefused()
    {
        var executor = CreateExecutor(new SingleRuleProvider(Rule()), new NullQuarantine());
        var plan = new CleanupPlan { UserAuthorized = false };
        plan.Items.Add(new ScanItem { Path = Path.Combine(_root, "a.tmp"), RuleId = "exec-temp", CategoryId = "test" });

        await Assert.ThrowsAsync<InvalidOperationException>(() => executor.ExecuteAsync(plan, null, CancellationToken.None));
    }

    [Fact]
    public async Task PermanentDeleteModeIsRefused()
    {
        var executor = CreateExecutor(new SingleRuleProvider(Rule()), new NullQuarantine());
        var plan = new CleanupPlan { UserAuthorized = true, Mode = CleanupMode.PermanentDelete };
        plan.Items.Add(new ScanItem { Path = Path.Combine(_root, "a.tmp"), RuleId = "exec-temp", CategoryId = "test" });

        await Assert.ThrowsAsync<InvalidOperationException>(() => executor.ExecuteAsync(plan, null, CancellationToken.None));
    }

    [Fact]
    public async Task UnknownRuleBlocksItem()
    {
        var executor = CreateExecutor(new SingleRuleProvider(Rule()), new NullQuarantine());
        var plan = new CleanupPlan { UserAuthorized = true };
        plan.Items.Add(new ScanItem { Path = Path.Combine(_root, "a.tmp"), RuleId = "does-not-exist", CategoryId = "test" });

        var result = await executor.ExecuteAsync(plan, null, CancellationToken.None);
        Assert.Single(result.Results);
        Assert.Equal(CleanupItemOutcome.BlockedBySafetyEngine, result.Results[0].Outcome);
        Assert.Equal(0, result.RecoveredBytes);
    }

    [Fact]
    public async Task ProtectedFileIsBlockedAtExecutionTime()
    {
        var rule = Rule();
        var protectedPath = Path.Combine(_root, "payload.exe");
        File.WriteAllText(protectedPath, "x");

        var executor = CreateExecutor(new SingleRuleProvider(rule), new NullQuarantine());
        var plan = new CleanupPlan { UserAuthorized = true };
        plan.Items.Add(new ScanItem { Path = protectedPath, RuleId = rule.Id, CategoryId = "test" });

        var result = await executor.ExecuteAsync(plan, null, CancellationToken.None);
        Assert.Equal(CleanupItemOutcome.BlockedBySafetyEngine, result.Results[0].Outcome);
        Assert.True(File.Exists(protectedPath));
    }

    [Fact]
    public void PlanOnlyContainsEligibleItems()
    {
        var rule = Rule();
        var executor = CreateExecutor(new SingleRuleProvider(rule), new NullQuarantine());
        var scan = new ScanResult();
        var category = new ScanCategory { Id = "test", Title = "Test", Status = CategoryScanStatus.Completed };
        category.Items.Add(new ScanItem { Path = Path.Combine(_root, "a.tmp"), RuleId = rule.Id, CategoryId = "test" });
        category.Items.Add(new ScanItem { Path = Path.Combine(_root, "b.tmp"), RuleId = rule.Id, CategoryId = "test", IsEligible = false });
        scan.Categories.Add(category);

        var plan = executor.CreatePlan(scan, new[] { "test" }, CleanupMode.Quarantine, true);
        Assert.Single(plan.Items);
    }

    [Fact]
    public void QuarantinePlanIsBuiltForIneligibleCategories()
    {
        var rule = Rule();
        var executor = CreateExecutor(new SingleRuleProvider(rule), new NullQuarantine());
        var scan = new ScanResult();
        scan.Categories.Add(new ScanCategory { Id = "risky", Title = "Risky", SafetyLevel = SafetyLevel.Risky, Status = CategoryScanStatus.Completed });

        var plan = executor.CreatePlan(scan, new[] { "risky" }, CleanupMode.Quarantine, true);
        Assert.Empty(plan.Items);
        Assert.NotEmpty(plan.Notes);
    }
}
