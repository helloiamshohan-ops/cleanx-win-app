namespace CleanXWIN.App.ViewModels;

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using CleanXWIN.App.Services;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using CleanXWIN.Shared;

/// <summary>
/// Registry Manager: conservative findings, verified backups and a restore path. Findings are
/// informational; nothing is deleted, and a backup is required before any change.
/// </summary>
public sealed class RegistryViewModel : PageViewModelBase
{
    private readonly IRegistryMaintenanceService _registry;
    private readonly IDialogService _dialogs;
    private readonly ToastService _toasts;
    private string _backupKeyPath = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\RunMRU";
    private string _summary = "No scan has been run yet.";
    private RegistryBackupRecord? _selectedBackup;

    public RegistryViewModel(IRegistryMaintenanceService registry, IDialogService dialogs, ToastService toasts)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));

        Findings = new ObservableCollection<RegistryFinding>();
        Backups = new ObservableCollection<RegistryBackupRecord>();

        ScanCommand = new AsyncRelayCommand(ScanAsync);
        BackupCommand = new AsyncRelayCommand(BackupAsync);
        RestoreCommand = new AsyncRelayCommand(RestoreAsync);
        RefreshBackupsCommand = new AsyncRelayCommand(LoadBackupsAsync);
    }

    /// <inheritdoc />
    public override string Key => "registry";

    /// <inheritdoc />
    public override string Title => "Registry Manager";

    /// <inheritdoc />
    public override string Subtitle => "Audit uninstall references and file associations, with verified backups";

    /// <inheritdoc />
    public override string Glyph => "\uE71D";

    /// <summary>Findings from the last scan.</summary>
    public ObservableCollection<RegistryFinding> Findings { get; }

    /// <summary>Existing registry backups.</summary>
    public ObservableCollection<RegistryBackupRecord> Backups { get; }

    /// <summary>Key path to back up.</summary>
    public string BackupKeyPath
    {
        get => _backupKeyPath;
        set => SetProperty(ref _backupKeyPath, value);
    }

    /// <summary>Selected backup.</summary>
    public RegistryBackupRecord? SelectedBackup
    {
        get => _selectedBackup;
        set => SetProperty(ref _selectedBackup, value);
    }

    /// <summary>Summary text.</summary>
    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    /// <summary>Scans for findings.</summary>
    public IAsyncRelayCommand ScanCommand { get; }

    /// <summary>Creates a backup of the entered key.</summary>
    public IAsyncRelayCommand BackupCommand { get; }

    /// <summary>Restores the selected backup.</summary>
    public IAsyncRelayCommand RestoreCommand { get; }

    /// <summary>Reloads the backup list.</summary>
    public IAsyncRelayCommand RefreshBackupsCommand { get; }

    /// <inheritdoc />
    public override async Task LoadAsync(CancellationToken cancellationToken = default) =>
        await LoadBackupsAsync().ConfigureAwait(true);

    private async Task ScanAsync()
    {
        await RunGuardedAsync(async () =>
        {
            var findings = await _registry.ScanAsync().ConfigureAwait(true);
            Findings.Clear();
            foreach (var finding in findings)
            {
                Findings.Add(finding);
            }

            Summary = findings.Count == 0
                ? "No issues found. The registry references looked consistent."
                : $"{findings.Count} finding(s). All of them are informational: CleanX WIN never removes registry keys automatically.";
        }).ConfigureAwait(true);
    }

    private async Task BackupAsync()
    {
        if (string.IsNullOrWhiteSpace(BackupKeyPath))
        {
            Summary = "Enter a registry key path first, for example HKCU\\Software\\Vendor\\Product.";
            return;
        }

        await RunGuardedAsync(async () =>
        {
            var record = await _registry.CreateBackupAsync(BackupKeyPath).ConfigureAwait(true);
            Backups.Insert(0, record);
            Summary = record.Verified
                ? $"Backup created and verified: {Humanize.Bytes(record.SizeBytes)} at {record.FilePath}"
                : $"Backup created but verification failed: {record.VerificationMessage}";

            _toasts.Show("Registry backup", record.Verified ? "Backup created and verified." : "Backup created, verification failed.",
                record.Verified ? FindingSeverity.Informational : FindingSeverity.High);
        }).ConfigureAwait(true);
    }

    private async Task LoadBackupsAsync()
    {
        await RunGuardedAsync(async () =>
        {
            var backups = await _registry.GetBackupsAsync().ConfigureAwait(true);
            Backups.Clear();
            foreach (var backup in backups.OrderByDescending(b => b.CreatedUtc))
            {
                Backups.Add(backup);
            }
        }).ConfigureAwait(true);
    }

    private async Task RestoreAsync()
    {
        if (SelectedBackup is null)
        {
            Summary = "Select a backup to restore.";
            return;
        }

        var confirmed = _dialogs.Confirm(
            "Restore registry backup?",
            $"The key {SelectedBackup.KeyPath} will be re-imported from a backup created {SelectedBackup.CreatedUtc.ToLocalTime():g}. "
            + "The backup is hash-verified immediately before the import. Restoring overwrites current values for that key.",
            "Restore backup",
            destructive: true);

        if (!confirmed)
        {
            return;
        }

        await RunGuardedAsync(async () =>
        {
            var ok = await _registry.RestoreBackupAsync(SelectedBackup.Id, userConfirmed: true).ConfigureAwait(true);
            Summary = ok
                ? "Backup restored successfully."
                : "Restore failed or the backup failed verification. Nothing was imported.";

            _toasts.Show("Registry restore", Summary, ok ? FindingSeverity.Informational : FindingSeverity.High);
        }).ConfigureAwait(true);
    }
}
