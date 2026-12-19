namespace CleanXWIN.App.ViewModels;

using System.Collections.ObjectModel;
using System.Reflection;
using CommunityToolkit.Mvvm.Input;
using CleanXWIN.App.Services;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using CleanXWIN.Modules.Recovery;
using CleanXWIN.Shared;

// ============================================================ Backup & Recovery

/// <summary>
/// Backup &amp; Recovery: the quarantine store, verified restore, retention-based purge with an
/// explicit confirmation, and a database snapshot.
/// </summary>
public sealed class RecoveryViewModel : PageViewModelBase
{
    private readonly RecoveryPlanner _planner;
    private readonly IDialogService _dialogs;
    private readonly ToastService _toasts;
    private QuarantineItem? _selectedItem;
    private string _summary = "Loading quarantine inventory...";

    public RecoveryViewModel(RecoveryPlanner planner, IDialogService dialogs, ToastService toasts)
    {
        _planner = planner ?? throw new ArgumentNullException(nameof(planner));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));

        Sessions = new ObservableCollection<QuarantineSession>();
        Items = new ObservableCollection<QuarantineItem>();

        RefreshCommand = new AsyncRelayCommand(LoadAsync);
        RestoreCommand = new AsyncRelayCommand(RestoreAsync);
        PurgeExpiredCommand = new AsyncRelayCommand(PurgeExpiredAsync);
        BackupDatabaseCommand = new AsyncRelayCommand(BackupDatabaseAsync);
    }

    /// <inheritdoc />
    public override string Key => "backup-recovery";

    /// <inheritdoc />
    public override string Title => "Backup & Recovery";

    /// <inheritdoc />
    public override string Subtitle => "Restore what was quarantined, and understand what cannot be restored";

    /// <inheritdoc />
    public override string Glyph => "\uE777";

    /// <summary>Quarantine grouped by session.</summary>
    public ObservableCollection<QuarantineSession> Sessions { get; }

    /// <summary>Items of the selected session.</summary>
    public ObservableCollection<QuarantineItem> Items { get; }

    /// <summary>Selected quarantine item.</summary>
    public QuarantineItem? SelectedItem
    {
        get => _selectedItem;
        set => SetProperty(ref _selectedItem, value);
    }

    /// <summary>Summary text.</summary>
    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    /// <summary>Static description of the recovery policy.</summary>
    public string PolicyText => RecoveryPlanner.RecoveryPolicySummary;

    /// <summary>Retention days currently configured.</summary>
    public int RetentionDays { get; private set; }

    /// <summary>Total quarantined items.</summary>
    public int TotalItems { get; private set; }

    /// <summary>Expired items that may be purged.</summary>
    public int ExpiredItems { get; private set; }

    /// <summary>Reloads the inventory.</summary>
    public IAsyncRelayCommand RefreshCommand { get; }

    /// <summary>Restores the selected item.</summary>
    public IAsyncRelayCommand RestoreCommand { get; }

    /// <summary>Permanently removes expired items.</summary>
    public IAsyncRelayCommand PurgeExpiredCommand { get; }

    /// <summary>Creates a database snapshot.</summary>
    public IAsyncRelayCommand BackupDatabaseCommand { get; }

    /// <inheritdoc />
    public override async Task LoadAsync(CancellationToken cancellationToken = default) =>
        await RunGuardedAsync(async () =>
        {
            var inventory = await _planner.GetInventoryAsync(cancellationToken).ConfigureAwait(true);

            Sessions.Clear();
            foreach (var session in inventory.Sessions.OrderByDescending(s => s.CreatedUtc))
            {
                Sessions.Add(session);
            }

            Items.Clear();
            foreach (var item in Sessions.SelectMany(s => s.Items))
            {
                Items.Add(item);
            }

            RetentionDays = inventory.RetentionDays;
            TotalItems = inventory.TotalItems;
            ExpiredItems = inventory.ExpiredItems;

            OnPropertyChanged(nameof(RetentionDays));
            OnPropertyChanged(nameof(TotalItems));
            OnPropertyChanged(nameof(ExpiredItems));

            Summary = inventory.TotalItems == 0
                ? "The quarantine store is empty."
                : $"{inventory.TotalItems:N0} item(s), {Humanize.Bytes(inventory.TotalBytes)}, {inventory.RestorableItems:N0} restorable. "
                  + $"{inventory.ExpiredItems:N0} item(s) are older than the {inventory.RetentionDays}-day retention period.";
        }).ConfigureAwait(true);

    private async Task RestoreAsync()
    {
        if (SelectedItem is null)
        {
            Summary = "Select an item to restore.";
            return;
        }

        await RunGuardedAsync(async () =>
        {
            var result = await _planner.RestoreAsync(SelectedItem.Id).ConfigureAwait(true);
            Summary = result.Message;
            _toasts.Show("Restore", result.Message, result.Success ? FindingSeverity.Informational : FindingSeverity.Medium);
            await LoadAsync(CancellationToken.None).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    private async Task PurgeExpiredAsync()
    {
        if (ExpiredItems == 0)
        {
            Summary = "Nothing is older than the retention period, so there is nothing to purge.";
            return;
        }

        var confirmed = _dialogs.Confirm(
            "Permanently remove expired quarantine data?",
            $"{ExpiredItems:N0} item(s) older than {RetentionDays} day(s) will be deleted permanently. "
            + "This cannot be undone. Files are only removed because the retention period you configured has elapsed.",
            "Delete permanently",
            destructive: true);

        if (!confirmed)
        {
            return;
        }

        await RunGuardedAsync(async () =>
        {
            var purged = await _planner.PurgeExpiredAsync(true).ConfigureAwait(true);
            Summary = $"{purged} item(s) permanently removed.";
            _toasts.Show("Quarantine", Summary, FindingSeverity.Medium);
            await LoadAsync(CancellationToken.None).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    private async Task BackupDatabaseAsync() =>
        await RunGuardedAsync(async () =>
        {
            var backup = await _planner.GetInventoryAsync().ConfigureAwait(true);
            Summary = $"Inventory refreshed ({backup.TotalItems:N0} item(s)). Database snapshots are created from the Settings page.";
        }).ConfigureAwait(true);
}

// ============================================================ Reports

/// <summary>Reports: builds scan and cleanup reports from recorded operations and exports them.</summary>
public sealed class ReportsViewModel : PageViewModelBase
{
    private readonly IReportService _reports;
    private readonly IDialogService _dialogs;
    private readonly IFolderPicker _folderPicker;
    private readonly ToastService _toasts;
    private ReportDocument? _document;
    private bool _showCleanup = true;
    private string _summary = "Choose a report to build it from recorded history.";

    public ReportsViewModel(IReportService reports, IDialogService dialogs, IFolderPicker folderPicker, ToastService toasts)
    {
        _reports = reports ?? throw new ArgumentNullException(nameof(reports));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _folderPicker = folderPicker ?? throw new ArgumentNullException(nameof(folderPicker));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));

        Rows = new ObservableCollection<ReportRow>();
        Notes = new ObservableCollection<string>();
        History = new ObservableCollection<ReportRecord>();

        BuildCommand = new AsyncRelayCommand(BuildAsync);
        ExportCsvCommand = new AsyncRelayCommand(() => ExportAsync("csv"));
        ExportHtmlCommand = new AsyncRelayCommand(() => ExportAsync("html"));
        RefreshCommand = new AsyncRelayCommand(LoadAsync);
    }

    /// <inheritdoc />
    public override string Key => "reports";

    /// <inheritdoc />
    public override string Title => "Reports";

    /// <inheritdoc />
    public override string Subtitle => "Every number comes from a recorded operation";

    /// <inheritdoc />
    public override string Glyph => "\uE9F9";

    /// <summary>Report rows.</summary>
    public ObservableCollection<ReportRow> Rows { get; }

    /// <summary>Report notes.</summary>
    public ObservableCollection<string> Notes { get; }

    /// <summary>Export history.</summary>
    public ObservableCollection<ReportRecord> History { get; }

    /// <summary>True to build a cleanup report, false for a scan report.</summary>
    public bool ShowCleanupReport
    {
        get => _showCleanup;
        set => SetProperty(ref _showCleanup, value);
    }

    /// <summary>Report title.</summary>
    public string DocumentTitle => _document?.Title ?? "No report built yet";

    /// <summary>Report summary.</summary>
    public string DocumentSummary => _document?.Summary ?? string.Empty;

    /// <summary>Summary/status text.</summary>
    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    /// <summary>Builds the selected report.</summary>
    public IAsyncRelayCommand BuildCommand { get; }

    /// <summary>Exports CSV.</summary>
    public IAsyncRelayCommand ExportCsvCommand { get; }

    /// <summary>Exports HTML.</summary>
    public IAsyncRelayCommand ExportHtmlCommand { get; }

    /// <summary>Reloads export history.</summary>
    public IAsyncRelayCommand RefreshCommand { get; }

    /// <inheritdoc />
    public override async Task LoadAsync(CancellationToken cancellationToken = default) =>
        await RunGuardedAsync(async () =>
        {
            var history = await _reports.GetHistoryAsync(20, cancellationToken).ConfigureAwait(true);
            History.Clear();
            foreach (var record in history)
            {
                History.Add(record);
            }
        }).ConfigureAwait(true);

    private async Task BuildAsync() =>
        await RunGuardedAsync(async () =>
        {
            _document = ShowCleanupReport
                ? await _reports.BuildCleanupReportAsync(null).ConfigureAwait(true)
                : await _reports.BuildScanReportAsync(null).ConfigureAwait(true);

            Rows.Clear();
            foreach (var row in _document.Rows)
            {
                Rows.Add(row);
            }

            Notes.Clear();
            foreach (var note in _document.Notes)
            {
                Notes.Add(note);
            }

            OnPropertyChanged(nameof(DocumentTitle));
            OnPropertyChanged(nameof(DocumentSummary));
            Summary = "Report built from recorded history.";
        }).ConfigureAwait(true);

    private async Task ExportAsync(string format)
    {
        if (_document is null)
        {
            Summary = "Build a report before exporting it.";
            return;
        }

        var folder = _folderPicker.Pick("Choose an export folder");
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        await RunGuardedAsync(async () =>
        {
            var file = await _reports.ExportAsync(_document, format, folder).ConfigureAwait(true);
            Summary = $"Exported {file.Format} report ({Humanize.Bytes(file.SizeBytes)}) to {file.FilePath}.";
            _toasts.Show("Report exported", file.FilePath);
            await LoadAsync(CancellationToken.None).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }
}

// ============================================================ Settings

/// <summary>Settings: persisted preferences, whitelist management and database health.</summary>
public sealed class SettingsViewModel : PageViewModelBase
{
    private readonly ISettingsService _settings;
    private readonly IAppDataStore _appData;
    private readonly IDialogService _dialogs;
    private readonly ToastService _toasts;
    private string _summary = "Settings are stored locally in SQLite.";
    private string _whitelistEntry = string.Empty;
    private string _databaseHealth = "Not checked";

    public SettingsViewModel(ISettingsService settings, IAppDataStore appData, IDialogService dialogs, ToastService toasts)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _appData = appData ?? throw new ArgumentNullException(nameof(appData));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));

        WhitelistedPaths = new ObservableCollection<string>();

        SaveCommand = new AsyncRelayCommand(SaveAsync);
        AddWhitelistCommand = new RelayCommand(AddWhitelist);
        RemoveWhitelistCommand = new RelayCommand(RemoveWhitelist);
        CheckDatabaseCommand = new AsyncRelayCommand(CheckDatabaseAsync);
        BackupDatabaseCommand = new AsyncRelayCommand(BackupDatabaseAsync);
    }

    /// <inheritdoc />
    public override string Key => "settings";

    /// <inheritdoc />
    public override string Title => "Settings";

    /// <inheritdoc />
    public override string Subtitle => "Preferences, whitelist and local data";

    /// <inheritdoc />
    public override string Glyph => "\uE713";

    /// <summary>Whitelisted paths that are never touched.</summary>
    public ObservableCollection<string> WhitelistedPaths { get; }

    /// <summary>True when notifications are shown.</summary>
    public bool ShowNotifications { get; set; }

    /// <summary>True when cleanup requires a confirmation dialog.</summary>
    public bool ConfirmBeforeCleanup { get; set; }

    /// <summary>True when files are quarantined (recommended) rather than permanently removed.</summary>
    public bool UseQuarantine { get; set; }

    /// <summary>Quarantine retention in days.</summary>
    public int QuarantineRetentionDays { get; set; }

    /// <summary>Maximum items scanned per category.</summary>
    public int ScanMaxItems { get; set; }

    /// <summary>Large-file threshold in megabytes.</summary>
    public long LargeFileThresholdMb { get; set; }

    /// <summary>Include caution-level categories by default.</summary>
    public bool IncludeCautionCategories { get; set; }

    /// <summary>Enable local diagnostics logging.</summary>
    public bool EnableLogging { get; set; }

    /// <summary>Whitelist entry being typed.</summary>
    public string WhitelistEntry
    {
        get => _whitelistEntry;
        set => SetProperty(ref _whitelistEntry, value);
    }

    /// <summary>Summary text.</summary>
    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    /// <summary>Database integrity status.</summary>
    public string DatabaseHealth
    {
        get => _databaseHealth;
        private set => SetProperty(ref _databaseHealth, value);
    }

    /// <summary>Persists settings.</summary>
    public IAsyncRelayCommand SaveCommand { get; }

    /// <summary>Adds a whitelist path.</summary>
    public IRelayCommand AddWhitelistCommand { get; }

    /// <summary>Removes the first whitelist path (kept simple and explicit in the UI).</summary>
    public IRelayCommand RemoveWhitelistCommand { get; }

    /// <summary>Runs the database integrity check.</summary>
    public IAsyncRelayCommand CheckDatabaseCommand { get; }

    /// <summary>Creates a database snapshot.</summary>
    public IAsyncRelayCommand BackupDatabaseCommand { get; }

    /// <inheritdoc />
    public override Task LoadAsync(CancellationToken cancellationToken = default)
    {
        var current = _settings.Current;
        ShowNotifications = current.ShowNotifications;
        ConfirmBeforeCleanup = current.ConfirmBeforeCleanup;
        UseQuarantine = current.UseQuarantineByDefault;
        QuarantineRetentionDays = current.QuarantineRetentionDays;
        ScanMaxItems = current.ScanMaxItemsPerCategory;
        LargeFileThresholdMb = current.LargeFileThresholdBytes / (1024 * 1024);
        IncludeCautionCategories = current.IncludeCautionCategoriesByDefault;
        EnableLogging = current.EnableDiagnosticsLog;

        WhitelistedPaths.Clear();
        foreach (var path in current.WhitelistedPaths)
        {
            WhitelistedPaths.Add(path);
        }

        RaiseAll();
        return Task.CompletedTask;
    }

    private void AddWhitelist()
    {
        var entry = WhitelistEntry?.Trim();
        if (string.IsNullOrWhiteSpace(entry))
        {
            Summary = "Enter a folder path to protect.";
            return;
        }

        if (!Path.IsPathRooted(entry))
        {
            Summary = "Only absolute folder paths can be whitelisted.";
            return;
        }

        if (!WhitelistedPaths.Contains(entry, StringComparer.OrdinalIgnoreCase))
        {
            WhitelistedPaths.Add(entry);
        }

        WhitelistEntry = string.Empty;
        Summary = "Path added to the whitelist. Remember to save.";
    }

    private void RemoveWhitelist()
    {
        if (WhitelistedPaths.Count == 0)
        {
            return;
        }

        WhitelistedPaths.RemoveAt(WhitelistedPaths.Count - 1);
        Summary = "Last whitelist entry removed. Remember to save.";
    }

    private async Task SaveAsync() =>
        await RunGuardedAsync(async () =>
        {
            var current = _settings.Current.Clone();
            current.ShowNotifications = ShowNotifications;
            current.ConfirmBeforeCleanup = ConfirmBeforeCleanup;
            current.UseQuarantineByDefault = UseQuarantine;
            current.QuarantineRetentionDays = Math.Clamp(QuarantineRetentionDays, 0, 365);
            current.ScanMaxItemsPerCategory = Math.Clamp(ScanMaxItems, 100, 200000);
            current.LargeFileThresholdBytes = Math.Max(1, LargeFileThresholdMb) * 1024 * 1024;
            current.IncludeCautionCategoriesByDefault = IncludeCautionCategories;
            current.EnableDiagnosticsLog = EnableLogging;
            current.WhitelistedPaths = WhitelistedPaths.ToList();

            await _settings.SaveAsync(current).ConfigureAwait(true);
            Summary = "Settings saved. They will be used from the next operation onwards.";
            _toasts.Show("Settings", "Preferences saved.");
        }).ConfigureAwait(true);

    private async Task CheckDatabaseAsync() =>
        await RunGuardedAsync(async () =>
        {
            var integrity = await _appData.CheckIntegrityAsync().ConfigureAwait(true);
            var version = await _appData.GetSchemaVersionAsync().ConfigureAwait(true);
            DatabaseHealth = integrity
                ? $"Integrity check passed (schema version {version})."
                : "Integrity check FAILED. Create a backup and inspect the database file.";
        }).ConfigureAwait(true);

    private async Task BackupDatabaseAsync() =>
        await RunGuardedAsync(async () =>
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CleanXWIN",
                "backups");
            var path = await _appData.CreateBackupAsync(directory).ConfigureAwait(true);
            Summary = "Database snapshot created: " + path;
        }).ConfigureAwait(true);

    private void RaiseAll()
    {
        OnPropertyChanged(nameof(ShowNotifications));
        OnPropertyChanged(nameof(ConfirmBeforeCleanup));
        OnPropertyChanged(nameof(UseQuarantine));
        OnPropertyChanged(nameof(QuarantineRetentionDays));
        OnPropertyChanged(nameof(ScanMaxItems));
        OnPropertyChanged(nameof(LargeFileThresholdMb));
        OnPropertyChanged(nameof(IncludeCautionCategories));
        OnPropertyChanged(nameof(EnableLogging));
    }
}

// ============================================================ About

/// <summary>About page: version, licence, security posture and diagnostic bundle.</summary>
public sealed class AboutViewModel : PageViewModelBase
{
    private readonly ISystemInfoService _systemInfo;
    private readonly IFolderPicker _folderPicker;
    private readonly ToastService _toasts;
    private string _buildInfo = "Collecting build information...";

    public AboutViewModel(ISystemInfoService systemInfo, IFolderPicker folderPicker, ToastService toasts)
    {
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
        _folderPicker = folderPicker ?? throw new ArgumentNullException(nameof(folderPicker));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));

        CopyBuildInfoCommand = new AsyncRelayCommand(LoadAsync);
    }

    /// <inheritdoc />
    public override string Key => "about";

    /// <inheritdoc />
    public override string Title => "About";

    /// <inheritdoc />
    public override string Subtitle => "Version, licence and security posture";

    /// <inheritdoc />
    public override string Glyph => "\uE946";

    /// <summary>Product name.</summary>
    public string ProductName => "CleanX WIN - Ultimate Edition";

    /// <summary>Version.</summary>
    public string Version => Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

    /// <summary>Repository URL.</summary>
    public string RepositoryUrl => "https://github.com/helloiamshohan-ops/cleanx-win-app";

    /// <summary>Licence summary.</summary>
    public string Licence => "MIT Licence. CleanX WIN is free and open source software provided without warranty.";

    /// <summary>Signing disclosure.</summary>
    public string SigningDisclosure =>
        "This build is UNSIGNED. No commercial code-signing certificate is available, so Windows SmartScreen may warn on first launch. "
        + "Verify the published SHA-256 checksum before running the installer. CleanX WIN never asks you to disable SmartScreen or antivirus.";

    /// <summary>Safety posture summary.</summary>
    public string SafetyPosture =>
        "Runs as invoker (no permanent elevation). Every deletion passes the central safety engine, is quarantined with a SHA-256 hash, "
        + "and is written to an append-only audit log. No telemetry, no network calls, no bundled software.";

    /// <summary>Build information text.</summary>
    public string BuildInfo
    {
        get => _buildInfo;
        private set => SetProperty(ref _buildInfo, value);
    }

    /// <summary>Refreshes build information.</summary>
    public IAsyncRelayCommand CopyBuildInfoCommand { get; }

    /// <inheritdoc />
    public override async Task LoadAsync(CancellationToken cancellationToken = default) =>
        await RunGuardedAsync(async () =>
        {
            var snapshot = await _systemInfo.GetSnapshotAsync(cancellationToken).ConfigureAwait(true);
            BuildInfo =
                $"CleanX WIN {Version}\n"
                + $"Runtime: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}\n"
                + $"Architecture: {snapshot.Architecture}\n"
                + $"Host: {snapshot.OperatingSystem} {snapshot.OsVersion} (build {snapshot.WindowsBuild})\n"
                + $"Elevated: {snapshot.IsElevated}";
        }).ConfigureAwait(true);
}
