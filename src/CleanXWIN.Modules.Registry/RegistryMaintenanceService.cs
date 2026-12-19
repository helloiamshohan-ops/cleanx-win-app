namespace CleanXWIN.Modules.Registry;

using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>
/// Conservative registry maintenance. The module reports findings and creates verified backups;
/// it never deletes keys on its own and classifies nothing as "invalid" unless the evidence is
/// deterministic (missing executable, orphaned uninstall reference, dangling file association).
/// </summary>
public sealed class RegistryMaintenanceService : IRegistryMaintenanceService
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string FileExtsKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\FileExts";

    private readonly IRegistryAccessor _registry;
    private readonly IRegistryBackupService _backup;
    private readonly IFileSystem _fileSystem;
    private readonly IAuditLogger _audit;

    public RegistryMaintenanceService(
        IRegistryAccessor registry,
        IRegistryBackupService backup,
        IFileSystem fileSystem,
        IAuditLogger audit)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _backup = backup ?? throw new ArgumentNullException(nameof(backup));
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<RegistryFinding>> ScanAsync(CancellationToken cancellationToken = default)
    {
        var findings = new List<RegistryFinding>();

        ScanUninstallReferences(RegistryHiveKind.LocalMachine, findings, cancellationToken);
        ScanUninstallReferences(RegistryHiveKind.LocalMachine32, findings, cancellationToken);
        ScanUninstallReferences(RegistryHiveKind.CurrentUser, findings, cancellationToken);
        ScanFileAssociations(findings, cancellationToken);

        return Task.FromResult<IReadOnlyList<RegistryFinding>>(findings);
    }

    /// <inheritdoc />
    public Task<RegistryBackupRecord> CreateBackupAsync(string keyPath, CancellationToken cancellationToken = default) =>
        _backup.BackupKeyAsync(keyPath, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<RegistryBackupRecord>> GetBackupsAsync(CancellationToken cancellationToken = default) =>
        _backup.ListAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<bool> RestoreBackupAsync(string backupId, bool userConfirmed, CancellationToken cancellationToken = default)
    {
        var success = await _backup.RestoreAsync(backupId, userConfirmed, cancellationToken).ConfigureAwait(false);

        await _audit.LogAsync(new AuditEntry
        {
            Area = "Registry",
            Action = "RestoreBackup",
            Subject = backupId,
            Outcome = success ? "Success" : "Failed",
            Detail = userConfirmed ? "User confirmed restore." : "Restore refused: no confirmation.",
        }, cancellationToken).ConfigureAwait(false);

        return success;
    }

    private void ScanUninstallReferences(RegistryHiveKind hive, List<RegistryFinding> findings, CancellationToken cancellationToken)
    {
        foreach (var subKey in _registry.GetSubKeys(hive, UninstallKey))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var values = _registry.GetValues(hive, subKey.FullPath);
            var map = values.GroupBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Value, StringComparer.OrdinalIgnoreCase);

            if (!map.TryGetValue("DisplayName", out var displayName) || string.IsNullOrWhiteSpace(displayName))
            {
                continue;
            }

            if (map.TryGetValue("SystemComponent", out var systemComponent) && systemComponent == "1")
            {
                continue;
            }

            map.TryGetValue("UninstallString", out var uninstallString);
            map.TryGetValue("InstallLocation", out var installLocation);
            map.TryGetValue("ParentKeyName", out var parentKey);

            if (!string.IsNullOrWhiteSpace(parentKey))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(uninstallString))
            {
                findings.Add(new RegistryFinding
                {
                    Category = "Uninstall reference",
                    KeyPath = subKey.FullPath,
                    CurrentValue = displayName,
                    Reason = "The entry has no UninstallString, so Windows cannot remove the application from Settings.",
                    Severity = FindingSeverity.Low,
                    ActionKind = RegistryActionKind.Informational,
                });
                continue;
            }

            if (!string.IsNullOrWhiteSpace(installLocation)
                && !installLocation.Contains('%')
                && !_fileSystem.DirectoryExists(installLocation.Trim('"')))
            {
                findings.Add(new RegistryFinding
                {
                    Category = "Missing install location",
                    KeyPath = subKey.FullPath,
                    CurrentValue = installLocation,
                    Reason = "The recorded installation folder no longer exists. The entry may be a leftover from a manual removal.",
                    Severity = FindingSeverity.Informational,
                    ActionKind = RegistryActionKind.Informational,
                });
            }
        }
    }

    private void ScanFileAssociations(List<RegistryFinding> findings, CancellationToken cancellationToken)
    {
        foreach (var extensionKey in _registry.GetSubKeys(RegistryHiveKind.CurrentUser, FileExtsKey))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var userChoicePath = extensionKey.FullPath + "\\UserChoice";
            if (!_registry.KeyExists(RegistryHiveKind.CurrentUser, userChoicePath))
            {
                continue;
            }

            var progId = _registry.GetValue(RegistryHiveKind.CurrentUser, userChoicePath, "ProgId");
            if (progId?.Value is not { Length: > 0 } value)
            {
                continue;
            }

            var classesPath = @"Software\Classes\" + value;
            if (_registry.KeyExists(RegistryHiveKind.LocalMachine, classesPath)
                || _registry.KeyExists(RegistryHiveKind.CurrentUser, classesPath))
            {
                continue;
            }

            findings.Add(new RegistryFinding
            {
                Category = "File association",
                KeyPath = userChoicePath,
                ValueName = "ProgId",
                CurrentValue = value,
                Reason = $"The handler '{value}' registered for '{extensionKey.Name}' does not exist. Windows will show it as an unknown association.",
                Severity = FindingSeverity.Low,
                ActionKind = RegistryActionKind.Informational,
            });
        }
    }
}
