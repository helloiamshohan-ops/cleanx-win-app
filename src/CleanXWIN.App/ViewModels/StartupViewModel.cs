namespace CleanXWIN.App.ViewModels;

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using CleanXWIN.App.Services;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using CleanXWIN.Modules.Startup;

/// <summary>
/// Startup Manager: inventory, reversible enable/disable and non-destructive advice. Security
/// software and Windows system tasks are deliberately read-only.
/// </summary>
public sealed class StartupViewModel : PageViewModelBase
{
    private readonly StartupAnalysisService _analysis;
    private readonly IStartupInventoryService _inventory;
    private readonly IDialogService _dialogs;
    private readonly ToastService _toasts;
    private StartupEntry? _selected;
    private string _summary = "Loading startup entries...";

    public StartupViewModel(
        StartupAnalysisService analysis,
        IStartupInventoryService inventory,
        IDialogService dialogs,
        ToastService toasts)
    {
        _analysis = analysis ?? throw new ArgumentNullException(nameof(analysis));
        _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));

        Entries = new ObservableCollection<StartupEntry>();
        Insights = new ObservableCollection<StartupInsight>();

        RefreshCommand = new AsyncRelayCommand(LoadAsync);
        EnableCommand = new AsyncRelayCommand(() => ToggleAsync(true));
        DisableCommand = new AsyncRelayCommand(() => ToggleAsync(false));
    }

    /// <inheritdoc />
    public override string Key => "startup";

    /// <inheritdoc />
    public override string Title => "Startup Manager";

    /// <inheritdoc />
    public override string Subtitle => "Everything that runs at sign-in, with reversible changes";

    /// <inheritdoc />
    public override string Glyph => "\uE7E8";

    /// <summary>Startup entries.</summary>
    public ObservableCollection<StartupEntry> Entries { get; }

    /// <summary>Analysis insights.</summary>
    public ObservableCollection<StartupInsight> Insights { get; }

    /// <summary>Selected entry.</summary>
    public StartupEntry? SelectedEntry
    {
        get => _selected;
        set => SetProperty(ref _selected, value);
    }

    /// <summary>Summary text.</summary>
    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    /// <summary>Reloads the inventory.</summary>
    public IAsyncRelayCommand RefreshCommand { get; }

    /// <summary>Enables the selected entry.</summary>
    public IAsyncRelayCommand EnableCommand { get; }

    /// <summary>Disables the selected entry.</summary>
    public IAsyncRelayCommand DisableCommand { get; }

    /// <inheritdoc />
    public override async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        await RunGuardedAsync(async () =>
        {
            var report = await _analysis.AnalyzeAsync(cancellationToken).ConfigureAwait(true);

            Entries.Clear();
            foreach (var entry in report.Entries)
            {
                Entries.Add(entry);
            }

            Insights.Clear();
            foreach (var insight in report.Insights)
            {
                Insights.Add(insight);
            }

            Summary = $"{report.EnabledCount} enabled, {report.DisabledCount} disabled, {report.RequiresReviewCount} needing review.";
        }).ConfigureAwait(true);
    }

    private async Task ToggleAsync(bool enable)
    {
        if (SelectedEntry is null)
        {
            Summary = "Select an entry first.";
            return;
        }

        var entry = SelectedEntry;

        if (!entry.CanToggle)
        {
            _dialogs.ShowInfo("Read-only entry", entry.ReviewReason ?? "This entry cannot be changed by CleanX WIN.");
            return;
        }

        var confirmed = _dialogs.Confirm(
            (enable ? "Enable " : "Disable ") + entry.Name + "?",
            (enable
                ? "The entry will start again at the next sign-in. Registry values are restored from the CleanX WIN backup when available."
                : "The entry will not start at the next sign-in. CleanX WIN records the original value so it can be restored exactly.")
            + "\n\nLocation: " + (entry.Location ?? entry.FilePath ?? "-"),
            enable ? "Enable entry" : "Disable entry");

        if (!confirmed)
        {
            return;
        }

        await RunGuardedAsync(async () =>
        {
            var ok = await _inventory.SetEnabledAsync(new StartupToggleRequest { Entry = entry, Enable = enable }).ConfigureAwait(true);
            Summary = ok
                ? $"{entry.Name} was {(enable ? "enabled" : "disabled")}."
                : $"{entry.Name} could not be changed. Administrator rights may be required.";

            _toasts.Show("Startup entry", Summary, ok ? FindingSeverity.Informational : FindingSeverity.Medium);
            await LoadAsync(CancellationToken.None).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }
}
