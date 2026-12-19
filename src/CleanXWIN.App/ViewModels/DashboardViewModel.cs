namespace CleanXWIN.App.ViewModels;

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using CleanXWIN.App.Services;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using CleanXWIN.Shared;

/// <summary>Dashboard: real machine state plus recorded history. No decorative values.</summary>
public sealed class DashboardViewModel : PageViewModelBase
{
    private readonly IDashboardService _dashboard;
    private readonly NavigationState _navigation;
    private DashboardSnapshot _snapshot = new();

    public DashboardViewModel(IDashboardService dashboard, NavigationState navigation)
    {
        _dashboard = dashboard ?? throw new ArgumentNullException(nameof(dashboard));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));

        Highlights = new ObservableCollection<DiagnosticItem>();
        RecentCleanups = new ObservableCollection<CleanupSessionRecord>();
        OpenSmartScanCommand = new RelayCommand(() => _navigation.Request("smart-scan"));
        OpenRecoveryCommand = new RelayCommand(() => _navigation.Request("backup-recovery"));
        OpenReportsCommand = new RelayCommand(() => _navigation.Request("reports"));
    }

    /// <inheritdoc />
    public override string Key => "dashboard";

    /// <inheritdoc />
    public override string Title => "Dashboard";

    /// <inheritdoc />
    public override string Subtitle => "Live system health, storage and maintenance history";

    /// <inheritdoc />
    public override string Glyph => "\uE80F";

    /// <summary>Real health score between 0 and 100.</summary>
    public int HealthScore => _snapshot.HealthScore;

    /// <summary>Plain-language health summary.</summary>
    public string HealthSummary => _snapshot.HealthSummary;

    /// <summary>Operating system description.</summary>
    public string OperatingSystem => string.IsNullOrWhiteSpace(_snapshot.System.Edition)
        ? _snapshot.System.OperatingSystem
        : $"{_snapshot.System.OperatingSystem} - {_snapshot.System.Edition}";

    /// <summary>CPU description.</summary>
    public string CpuDescription => $"{_snapshot.System.CpuName} ({_snapshot.System.CpuCores} cores / {_snapshot.System.CpuLogicalProcessors} threads)";

    /// <summary>Memory description.</summary>
    public string MemoryDescription => string.Format(
        System.Globalization.CultureInfo.InvariantCulture,
        "{0} in use of {1} ({2:0.#}%)",
        Humanize.Bytes((long)_snapshot.System.UsedPhysicalMemoryBytes),
        Humanize.Bytes((long)_snapshot.System.TotalPhysicalMemoryBytes),
        _snapshot.System.MemoryLoadPercent);

    /// <summary>Primary disk description.</summary>
    public string DiskDescription
    {
        get
        {
            var disk = _snapshot.System.Disks.FirstOrDefault(d => d.IsReady);
            return disk is null
                ? "No ready volume reported."
                : string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "{0} free of {1} ({2:0.#}% used)",
                    Humanize.Bytes(disk.FreeBytes),
                    Humanize.Bytes(disk.TotalBytes),
                    disk.UsedPercent);
        }
    }

    /// <summary>Primary disk used percent, used by the usage bar.</summary>
    public double DiskUsedPercent => _snapshot.System.Disks.FirstOrDefault(d => d.IsReady)?.UsedPercent ?? 0;

    /// <summary>Memory load percent, used by the usage bar.</summary>
    public double MemoryLoadPercent => _snapshot.System.MemoryLoadPercent;

    /// <summary>Last scan description.</summary>
    public string LastScan => Humanize.Relative(_snapshot.LastScanUtc);

    /// <summary>Last cleanup description.</summary>
    public string LastCleanup => Humanize.Relative(_snapshot.LastCleanupUtc);

    /// <summary>Lifetime recovered bytes.</summary>
    public string LifetimeRecovered => Humanize.Bytes(_snapshot.LifetimeRecoveredBytes);

    /// <summary>Number of restorable quarantined items.</summary>
    public int QuarantinedItems => _snapshot.QuarantinedItems;

    /// <summary>Bytes held in quarantine.</summary>
    public string QuarantinedSize => Humanize.Bytes(_snapshot.QuarantinedBytes);

    /// <summary>True when the process runs elevated.</summary>
    public bool IsElevated => _snapshot.System.IsElevated;

    /// <summary>Elevation badge text.</summary>
    public string ElevationText => IsElevated ? "Running as administrator" : "Running as standard user";

    /// <summary>Machine name.</summary>
    public string MachineName => _snapshot.System.MachineName;

    /// <summary>Health highlights with explanations.</summary>
    public ObservableCollection<DiagnosticItem> Highlights { get; }

    /// <summary>Most recent cleanup sessions.</summary>
    public ObservableCollection<CleanupSessionRecord> RecentCleanups { get; }

    /// <summary>Opens the Smart Scan page.</summary>
    public IRelayCommand OpenSmartScanCommand { get; }

    /// <summary>Opens the backup and recovery page.</summary>
    public IRelayCommand OpenRecoveryCommand { get; }

    /// <summary>Opens the reports page.</summary>
    public IRelayCommand OpenReportsCommand { get; }

    /// <inheritdoc />
    public override async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        await RunGuardedAsync(async () =>
        {
            _snapshot = await _dashboard.GetSnapshotAsync(cancellationToken).ConfigureAwait(true);

            Highlights.Clear();
            foreach (var item in _snapshot.Highlights)
            {
                Highlights.Add(item);
            }

            RecentCleanups.Clear();
            foreach (var session in _snapshot.RecentCleanups)
            {
                RecentCleanups.Add(session);
            }

            RaiseAll();
        }).ConfigureAwait(true);
    }

    private void RaiseAll()
    {
        OnPropertyChanged(nameof(HealthScore));
        OnPropertyChanged(nameof(HealthSummary));
        OnPropertyChanged(nameof(OperatingSystem));
        OnPropertyChanged(nameof(CpuDescription));
        OnPropertyChanged(nameof(MemoryDescription));
        OnPropertyChanged(nameof(DiskDescription));
        OnPropertyChanged(nameof(DiskUsedPercent));
        OnPropertyChanged(nameof(MemoryLoadPercent));
        OnPropertyChanged(nameof(LastScan));
        OnPropertyChanged(nameof(LastCleanup));
        OnPropertyChanged(nameof(LifetimeRecovered));
        OnPropertyChanged(nameof(QuarantinedItems));
        OnPropertyChanged(nameof(QuarantinedSize));
        OnPropertyChanged(nameof(IsElevated));
        OnPropertyChanged(nameof(ElevationText));
        OnPropertyChanged(nameof(MachineName));
    }
}
