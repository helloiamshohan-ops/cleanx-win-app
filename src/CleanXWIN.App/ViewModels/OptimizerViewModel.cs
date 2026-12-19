namespace CleanXWIN.App.ViewModels;

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using CleanXWIN.App.Services;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using CleanXWIN.Modules.Optimizer;

/// <summary>
/// System Optimizer: measured diagnostics and explained recommendations. The only in-app change
/// offered is the Storage Sense toggle, which is backed up before it is written.
/// </summary>
public sealed class OptimizerViewModel : PageViewModelBase
{
    private readonly OptimizerRecommendationService _recommendations;
    private readonly ISystemOptimizerService _optimizer;
    private readonly IDialogService _dialogs;
    private readonly ToastService _toasts;
    private OptimizerReport _report = new();
    private string _summary = "Collecting diagnostics...";
    private bool _storageSenseEnabled;

    public OptimizerViewModel(
        OptimizerRecommendationService recommendations,
        ISystemOptimizerService optimizer,
        IDialogService dialogs,
        ToastService toasts)
    {
        _recommendations = recommendations ?? throw new ArgumentNullException(nameof(recommendations));
        _optimizer = optimizer ?? throw new ArgumentNullException(nameof(optimizer));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));

        Recommendations = new ObservableCollection<OptimizerRecommendationService.Recommendation>();
        Diagnostics = new ObservableCollection<DiagnosticItem>();

        RefreshCommand = new AsyncRelayCommand(LoadAsync);
        ToggleStorageSenseCommand = new AsyncRelayCommand(ToggleStorageSenseAsync);
    }

    /// <inheritdoc />
    public override string Key => "optimizer";

    /// <inheritdoc />
    public override string Title => "System Optimizer";

    /// <inheritdoc />
    public override string Subtitle => "Real diagnostics and reversible settings - no registry tweaks";

    /// <inheritdoc />
    public override string Glyph => "\uE9D2";

    /// <summary>Recommendations derived from the report.</summary>
    public ObservableCollection<OptimizerRecommendationService.Recommendation> Recommendations { get; }

    /// <summary>Measured diagnostics.</summary>
    public ObservableCollection<DiagnosticItem> Diagnostics { get; }

    /// <summary>Memory summary.</summary>
    public string MemorySummary => _report.MemorySummary;

    /// <summary>Disk summary.</summary>
    public string DiskSummary => _report.DiskSummary;

    /// <summary>Power plan.</summary>
    public string PowerPlan => _report.PowerPlanName;

    /// <summary>Windows Update state.</summary>
    public string WindowsUpdateState => _report.WindowsUpdateSummary;

    /// <summary>Network summary.</summary>
    public string NetworkSummary => _report.NetworkSummary;

    /// <summary>Background application policy.</summary>
    public string BackgroundApps => _report.BackgroundAppsSummary;

    /// <summary>Storage Sense summary.</summary>
    public string StorageSenseSummary => _report.StorageSenseSummary;

    /// <summary>Storage Sense toggle state.</summary>
    public bool StorageSenseEnabled
    {
        get => _storageSenseEnabled;
        private set
        {
            if (SetProperty(ref _storageSenseEnabled, value))
            {
                OnPropertyChanged(nameof(StorageSenseActionLabel));
            }
        }
    }

    /// <summary>Label of the Storage Sense action button.</summary>
    public string StorageSenseActionLabel => StorageSenseEnabled ? "Turn Storage Sense off" : "Turn Storage Sense on";

    /// <summary>Summary text.</summary>
    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    /// <summary>Refreshes the report.</summary>
    public IAsyncRelayCommand RefreshCommand { get; }

    /// <summary>Toggles Storage Sense.</summary>
    public IAsyncRelayCommand ToggleStorageSenseCommand { get; }

    /// <inheritdoc />
    public override async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        await RunGuardedAsync(async () =>
        {
            var (report, recommendations) = await _recommendations.AnalyzeAsync(cancellationToken).ConfigureAwait(true);
            _report = report;
            StorageSenseEnabled = report.StorageSenseEnabled;

            Diagnostics.Clear();
            foreach (var diagnostic in report.Diagnostics)
            {
                Diagnostics.Add(diagnostic);
            }

            Recommendations.Clear();
            foreach (var recommendation in recommendations)
            {
                Recommendations.Add(recommendation);
            }

            Summary = "Diagnostics collected. Recommendations explain what changes, why it matters and how to reverse it.";
            RaiseAll();
        }).ConfigureAwait(true);
    }

    private async Task ToggleStorageSenseAsync()
    {
        var target = !StorageSenseEnabled;

        var confirmed = _dialogs.Confirm(
            (target ? "Enable" : "Disable") + " Storage Sense?",
            "CleanX WIN writes the Storage Sense policy value for the current user and takes a registry backup first.\n\n"
            + (target
                ? "Windows may then remove temporary files and Recycle Bin contents automatically according to its own schedule."
                : "Windows will stop removing temporary files automatically."),
            target ? "Enable Storage Sense" : "Disable Storage Sense");

        if (!confirmed)
        {
            return;
        }

        await RunGuardedAsync(async () =>
        {
            var ok = await _optimizer.TrySetStorageSenseEnabledAsync(target).ConfigureAwait(true);
            Summary = ok
                ? $"Storage Sense is now {(target ? "enabled" : "disabled")}. A registry backup was created first."
                : "The Storage Sense value could not be written.";

            _toasts.Show("Storage Sense", Summary, ok ? FindingSeverity.Informational : FindingSeverity.High);
            await LoadAsync(CancellationToken.None).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    private void RaiseAll()
    {
        OnPropertyChanged(nameof(MemorySummary));
        OnPropertyChanged(nameof(DiskSummary));
        OnPropertyChanged(nameof(PowerPlan));
        OnPropertyChanged(nameof(WindowsUpdateState));
        OnPropertyChanged(nameof(NetworkSummary));
        OnPropertyChanged(nameof(BackgroundApps));
        OnPropertyChanged(nameof(StorageSenseSummary));
    }
}
