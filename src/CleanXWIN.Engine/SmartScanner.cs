namespace CleanXWIN.Engine;

using CleanXWIN.Core.Paths;
using CleanXWIN.Core.Rules;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>
/// Rule-driven scanner. It never deletes anything: it enumerates the folders a rule declares,
/// passes every candidate through the safety engine, and returns verifiable measurements.
/// Access failures are counted and surfaced instead of being hidden.
/// </summary>
public sealed class SmartScanner : IScanner
{
    private const int MaxSkippedItemsPerCategory = 500;

    private readonly ICleanupRuleProvider _ruleProvider;
    private readonly ICategoryCatalog _catalog;
    private readonly IFileSystem _fileSystem;
    private readonly IPathSafetyValidator _safety;
    private readonly TemplateExpander _expander;
    private readonly IPlatformInfo _platform;
    private readonly IClock _clock;
    private readonly ISettingsService _settings;
    private readonly IRecycleBinService _recycleBin;

    public SmartScanner(
        ICleanupRuleProvider ruleProvider,
        ICategoryCatalog catalog,
        IFileSystem fileSystem,
        IPathSafetyValidator safety,
        TemplateExpander expander,
        IPlatformInfo platform,
        IClock clock,
        ISettingsService settings,
        IRecycleBinService recycleBin)
    {
        _ruleProvider = ruleProvider ?? throw new ArgumentNullException(nameof(ruleProvider));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _safety = safety ?? throw new ArgumentNullException(nameof(safety));
        _expander = expander ?? throw new ArgumentNullException(nameof(expander));
        _platform = platform ?? throw new ArgumentNullException(nameof(platform));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _recycleBin = recycleBin ?? throw new ArgumentNullException(nameof(recycleBin));
    }

    /// <inheritdoc />
    public async Task<ScanResult> ScanAsync(ScanRequest request, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var result = new ScanResult { SessionId = Guid.NewGuid().ToString("N"), StartedUtc = _clock.UtcNow };

        var wanted = BuildCategorySelection(request);

        foreach (var category in wanted)
        {
            cancellationToken.ThrowIfCancellationRequested();
            category.Status = CategoryScanStatus.Scanning;
            progress?.Report(new ScanProgress(category.Id, null, 0, 0, 0));

            try
            {
                if (string.Equals(category.SpecialActionId, "recycle-bin", StringComparison.OrdinalIgnoreCase))
                {
                    await ScanRecycleBinAsync(category, cancellationToken).ConfigureAwait(false);
                }
                else if (!string.IsNullOrEmpty(category.SpecialActionId))
                {
                    // Registry/clipboard/DNS actions are executed directly and cannot be measured in bytes.
                    category.Status = CategoryScanStatus.Completed;
                    category.StatusDetail = "Executed through a direct Windows action; no file measurement.";
                }
                else
                {
                    ScanFileCategory(category, request, progress, cancellationToken);
                }
            }
            catch (OperationCanceledException)
            {
                category.Status = CategoryScanStatus.Cancelled;
                result.IsCancelled = true;
                throw;
            }
            catch (Exception ex)
            {
                category.Status = CategoryScanStatus.Failed;
                category.StatusDetail = ex.Message;
                result.Errors.Add($"{category.Title}: {ex.Message}");
            }

            if (category.Status == CategoryScanStatus.Scanning)
            {
                category.Status = CategoryScanStatus.Completed;
            }

            progress?.Report(new ScanProgress(category.Id, null, category.FilesFound, category.TotalBytes, 1));
            result.Categories.Add(category);
        }

        // Categories that were filtered out are still reported so the UI never silently loses rows.
        foreach (var category in _catalog.CreateCategories())
        {
            if (result.Categories.Any(c => c.Id == category.Id))
            {
                continue;
            }

            category.Status = CategoryScanStatus.Skipped;
            category.StatusDetail = "Not included in this scan.";
            result.Categories.Add(category);
        }

        result.CompletedUtc = _clock.UtcNow;
        return result;
    }

    private List<ScanCategory> BuildCategorySelection(ScanRequest request)
    {
        var all = new List<ScanCategory>(_catalog.CreateCategories());

        if (request.IncludePrivacyCategories)
        {
            foreach (var privacy in _catalog.CreatePrivacyCategories().Where(p => p.IsImplemented))
            {
                all.Add(new ScanCategory
                {
                    Id = privacy.Id,
                    Title = privacy.Title,
                    Description = privacy.Impact,
                    Group = privacy.Group,
                    SafetyLevel = SafetyLevel.Caution,
                    SelectedByDefault = privacy.IsSelectedByDefault,
                    SpecialActionId = privacy.SpecialActionId,
                });
            }
        }

        IEnumerable<ScanCategory> filtered = all;

        if (request.CategoryIds.Count > 0)
        {
            filtered = filtered.Where(c => request.CategoryIds.Contains(c.Id, StringComparer.OrdinalIgnoreCase));
        }

        if (!request.IncludeCautionCategories)
        {
            filtered = filtered.Where(c => c.SafetyLevel == SafetyLevel.Safe);
        }

        if (!request.IncludeRiskyCategories)
        {
            filtered = filtered.Where(c => c.SafetyLevel != SafetyLevel.Risky);
        }

        return filtered.ToList();
    }

    private async Task ScanRecycleBinAsync(ScanCategory category, CancellationToken cancellationToken)
    {
        var info = await _recycleBin.QueryAsync(cancellationToken).ConfigureAwait(false);

        if (!info.Available)
        {
            category.Status = CategoryScanStatus.Failed;
            category.StatusDetail = "The Recycle Bin could not be queried on this system.";
            return;
        }

        category.OverrideTotalBytes = info.Bytes;
        category.OverrideFileCount = info.ItemCount;
        category.Status = CategoryScanStatus.Completed;
        category.StatusDetail = $"{info.ItemCount:N0} item(s) measured through the shell API.";
    }

    private void ScanFileCategory(ScanCategory category, ScanRequest request, IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        var rules = _ruleProvider.ForCategory(category.Id)
            .Where(r => r.SafetyLevel != SafetyLevel.Risky)
            .Where(r => !_settings.Current.DisabledRuleIds.Contains(r.Id, StringComparer.OrdinalIgnoreCase))
            .Where(r => r.MinimumWindowsBuild == 0 || _platform.WindowsBuild >= r.MinimumWindowsBuild)
            .ToList();

        if (rules.Count == 0)
        {
            category.Status = CategoryScanStatus.Skipped;
            category.StatusDetail = "No enabled cleaner rule targets this category.";
            return;
        }

        var maxItems = request.MaxItemsPerCategory > 0 ? request.MaxItemsPerCategory : 5000;
        var processed = 0;
        var skippedRetained = 0;
        var accessErrors = 0;
        var notes = new List<string>();

        foreach (var rule in rules)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var roots = new List<string>();
            foreach (var template in rule.LocationTemplates)
            {
                foreach (var root in _expander.Expand(template, cancellationToken))
                {
                    if (!roots.Contains(root, StringComparer.OrdinalIgnoreCase)
                        && !_fileSystem.IsReparsePoint(root))
                    {
                        roots.Add(root);
                    }
                }
            }

            if (roots.Count == 0)
            {
                continue;
            }

            if (rule.RequiresElevation && !_platform.IsElevated)
            {
                notes.Add($"{rule.Name}: some locations require administrator rights.");
            }

            var context = new SafetyContext
            {
                Rule = rule,
                AllowedRoots = roots,
                WhitelistedPaths = _settings.Current.WhitelistedPaths,
                IsAutomatedRun = request.IsAutomated,
                UserAuthorized = false,
                IsReadOnlyMeasurement = true,
                NowUtc = _clock.UtcNow,
            };

            foreach (var root in roots)
            {
                foreach (var file in _fileSystem.EnumerateFiles(root, rule.RecurseSubdirectories, rule.ExcludedDirectoryNames, (_, _) => accessErrors++, cancellationToken))
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (processed >= maxItems)
                    {
                        notes.Add($"Item limit of {maxItems:N0} reached for this category.");
                        break;
                    }

                    processed++;

                    var fileName = System.IO.Path.GetFileName(file);
                    if (rule.ExcludedFileNames.Count > 0
                        && CleanXWIN.Shared.GlobMatcher.IsMatchAny(fileName, rule.ExcludedFileNames))
                    {
                        continue;
                    }

                    long size;
                    try
                    {
                        size = _fileSystem.GetFileSize(file);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        accessErrors++;
                        continue;
                    }

                    if (size <= 0)
                    {
                        continue;
                    }

                    var assessment = _safety.Validate(file, context);
                    if (!assessment.IsAllowed)
                    {
                        // Pattern mismatches are not candidates at all; every other rejection is work
                        // the user should be able to see was skipped.
                        if (assessment.Reason is not (SkipReason.PatternNotAllowed or SkipReason.NotFound))
                        {
                            category.SkippedNotRetained++;
                        }

                        if (skippedRetained < MaxSkippedItemsPerCategory && assessment.Reason is SkipReason.Locked or SkipReason.AccessDenied or SkipReason.ProtectedPath)
                        {
                            category.Items.Add(new ScanItem
                            {
                                Path = file,
                                SizeBytes = size,
                                LastWriteUtc = SafeLastWrite(file),
                                CategoryId = category.Id,
                                RuleId = rule.Id,
                                SafetyLevel = rule.SafetyLevel,
                                IsEligible = false,
                                SkipReason = assessment.Reason,
                                SkipDetail = assessment.Explanation,
                            });
                            skippedRetained++;
                        }

                        continue;
                    }

                    category.Items.Add(new ScanItem
                    {
                        Path = assessment.CanonicalPath,
                        SizeBytes = size,
                        LastWriteUtc = SafeLastWrite(file),
                        CategoryId = category.Id,
                        RuleId = rule.Id,
                        SafetyLevel = rule.SafetyLevel,
                    });

                    if (processed % 250 == 0)
                    {
                        progress?.Report(new ScanProgress(category.Id, file, processed, category.TotalBytes, null));
                    }
                }
            }
        }

        if (accessErrors > 0)
        {
            notes.Add($"{accessErrors:N0} location(s) could not be read (access denied or in use).");
        }

        if (category.SkippedNotRetained > 0)
        {
            notes.Add($"{category.SkippedNotRetained:N0} item(s) were skipped by safety rules (too recent, whitelisted or protected).");
        }

        category.Status = CategoryScanStatus.Completed;
        category.StatusDetail = notes.Count == 0 ? null : string.Join(" ", notes.Distinct());
    }

    private DateTime SafeLastWrite(string path)
    {
        try
        {
            return _fileSystem.GetLastWriteTimeUtc(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return DateTime.MinValue;
        }
    }
}
