namespace CleanXWIN.Modules.Privacy;

using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>
/// Privacy maintenance. File-based categories run through the same safety engine and quarantine as
/// the cleaner; registry history is backed up before it is removed; clipboard and DNS actions use
/// documented Windows mechanisms. Cookies, sessions, passwords and payment data are never touched.
/// </summary>
public sealed class PrivacyService : IPrivacyService
{
    private const string RunMruKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\RunMRU";

    private readonly ICategoryCatalog _catalog;
    private readonly IScanner _scanner;
    private readonly ICleanupExecutor _executor;
    private readonly IRegistryAccessor _registry;
    private readonly IRegistryBackupService _registryBackup;
    private readonly IClipboardService _clipboard;
    private readonly IProcessRunner _processRunner;
    private readonly IAuditLogger _audit;

    public PrivacyService(
        ICategoryCatalog catalog,
        IScanner scanner,
        ICleanupExecutor executor,
        IRegistryAccessor registry,
        IRegistryBackupService registryBackup,
        IClipboardService clipboard,
        IProcessRunner processRunner,
        IAuditLogger audit)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
        _executor = executor ?? throw new ArgumentNullException(nameof(executor));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _registryBackup = registryBackup ?? throw new ArgumentNullException(nameof(registryBackup));
        _clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
    }

    /// <inheritdoc />
    public IReadOnlyList<PrivacyCategory> GetCategories() => _catalog.CreatePrivacyCategories();

    /// <inheritdoc />
    public async Task<ScanResult> ScanAsync(
        IReadOnlyList<string> categoryIds,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        var implemented = GetCategories().Where(c => c.IsImplemented).Select(c => c.Id).ToList();
        var requested = categoryIds.Count == 0
            ? implemented
            : categoryIds.Where(id => implemented.Contains(id, StringComparer.OrdinalIgnoreCase)).ToList();

        var request = new ScanRequest
        {
            CategoryIds = requested,
            IncludePrivacyCategories = true,
            IncludeCautionCategories = true,
            DeepScan = true,
        };

        return await _scanner.ScanAsync(request, progress, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<CleanupResult> CleanAsync(
        ScanResult scan,
        IReadOnlyList<string> categoryIds,
        bool userAuthorized,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(categoryIds);

        if (!userAuthorized)
        {
            throw new InvalidOperationException("Privacy cleanup requires explicit user authorization.");
        }

        var result = new CleanupResult
        {
            ScanSessionId = scan.SessionId,
            Mode = CleanupMode.Quarantine,
            StartedUtc = DateTime.UtcNow,
        };

        var fileCategories = new List<string>();
        foreach (var categoryId in categoryIds)
        {
            var category = scan.FindCategory(categoryId);
            if (category is null)
            {
                continue;
            }

            if (string.IsNullOrEmpty(category.SpecialActionId))
            {
                fileCategories.Add(categoryId);
                continue;
            }

            // Shell/registry-based privacy actions.
            switch (category.SpecialActionId)
            {
                case "privacy-runmru":
                {
                    var removed = await ClearRunHistoryAsync(cancellationToken).ConfigureAwait(false);
                    result.Results.Add(new CleanupItemResult
                    {
                        Path = "HKCU\\" + RunMruKey,
                        SizeBytes = 0,
                        CategoryId = categoryId,
                        Outcome = removed ? CleanupItemOutcome.Deleted : CleanupItemOutcome.Failed,
                        Message = removed
                            ? "Run dialog history removed after taking a registry backup."
                            : "Run dialog history could not be cleared.",
                    });
                    break;
                }

                case "privacy-clipboard":
                {
                    var cleared = _clipboard.Clear();
                    await _audit.LogAsync(new AuditEntry
                    {
                        Area = "Privacy",
                        Action = "ClearClipboard",
                        Outcome = cleared ? "Success" : "Failed",
                        Detail = cleared ? "Clipboard emptied through the Win32 clipboard API." : "Another process holds the clipboard open.",
                    }, cancellationToken).ConfigureAwait(false);

                    result.Results.Add(new CleanupItemResult
                    {
                        Path = "Clipboard",
                        SizeBytes = 0,
                        CategoryId = categoryId,
                        Outcome = cleared ? CleanupItemOutcome.Deleted : CleanupItemOutcome.Failed,
                        Message = cleared ? "Clipboard cleared." : "The clipboard was locked by another application.",
                    });
                    break;
                }

                case "privacy-dns":
                {
                    var flush = await FlushDnsAsync(cancellationToken).ConfigureAwait(false);
                    result.Results.Add(new CleanupItemResult
                    {
                        Path = "DNS resolver cache",
                        SizeBytes = 0,
                        CategoryId = categoryId,
                        Outcome = flush.ExitCode == 0 ? CleanupItemOutcome.Deleted : CleanupItemOutcome.Failed,
                        Message = flush.ExitCode == 0 ? "DNS cache flushed." : flush.CombinedOutput.Trim(),
                    });
                    break;
                }
            }
        }

        if (fileCategories.Count > 0)
        {
            var plan = _executor.CreatePlan(scan, fileCategories, CleanupMode.Quarantine, true);
            var fileResult = await _executor.ExecuteAsync(plan, progress, cancellationToken).ConfigureAwait(false);
            result.Results.AddRange(fileResult.Results);
        }

        result.CompletedUtc = DateTime.UtcNow;
        return result;
    }

    /// <inheritdoc />
    public async Task<ProcessResult> FlushDnsAsync(CancellationToken cancellationToken = default)
    {
        var result = await _processRunner.RunAsync(new ProcessRunRequest
        {
            FileName = Path.Combine(Environment.SystemDirectory, "ipconfig.exe"),
            Arguments = "/flushdns",
            TimeoutSeconds = 60,
        }, cancellationToken).ConfigureAwait(false);

        await _audit.LogAsync(new AuditEntry
        {
            Area = "Privacy",
            Action = "FlushDns",
            Outcome = result.ExitCode == 0 ? "Success" : "Failed",
            Detail = result.CombinedOutput.Trim(),
        }, cancellationToken).ConfigureAwait(false);

        return result;
    }

    private async Task<bool> ClearRunHistoryAsync(CancellationToken cancellationToken)
    {
        // Always back up first: the backup is what makes this operation reversible.
        try
        {
            await _registryBackup.BackupKeyAsync("HKCU\\" + RunMruKey, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await _audit.LogAsync(new AuditEntry
            {
                Area = "Privacy",
                Action = "ClearRunHistory",
                Outcome = "Blocked",
                Detail = "Registry backup failed, so nothing was removed: " + ex.Message,
            }, cancellationToken).ConfigureAwait(false);

            return false;
        }

        var values = _registry.GetValues(RegistryHiveKind.CurrentUser, RunMruKey);
        var allRemoved = values.Count > 0;

        foreach (var value in values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var removed = _registry.TryDeleteValue(RegistryHiveKind.CurrentUser, RunMruKey, value.Name, out _);
            allRemoved &= removed;
        }

        await _audit.LogAsync(new AuditEntry
        {
            Area = "Privacy",
            Action = "ClearRunHistory",
            Outcome = allRemoved ? "Success" : "Partial",
            Detail = $"{values.Count} value(s) targeted; backup created first.",
        }, cancellationToken).ConfigureAwait(false);

        return allRemoved;
    }
}
