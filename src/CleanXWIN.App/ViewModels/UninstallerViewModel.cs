namespace CleanXWIN.App.ViewModels;

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using CleanXWIN.App.Services;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using CleanXWIN.Shared;

/// <summary>
/// Advanced Uninstaller: inventory, search and uninstallation through the commands Windows
/// registered for each product, followed by a read-only leftover analysis.
/// </summary>
public sealed class UninstallerViewModel : PageViewModelBase
{
    private readonly IApplicationInventoryService _inventory;
    private readonly IUninstallService _uninstaller;
    private readonly IDialogService _dialogs;
    private readonly ToastService _toasts;
    private readonly List<InstalledApplication> _all = new();

    private InstalledApplication? _selected;
    private string _searchText = string.Empty;
    private bool _silent;
    private bool _includeSystemComponents;
    private string _summary = "Loading the installed application inventory...";

    public UninstallerViewModel(
        IApplicationInventoryService inventory,
        IUninstallService uninstaller,
        IDialogService dialogs,
        ToastService toasts)
    {
        _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
        _uninstaller = uninstaller ?? throw new ArgumentNullException(nameof(uninstaller));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));

        Applications = new ObservableCollection<InstalledApplication>();
        Leftovers = new ObservableCollection<LeftoverCandidate>();

        RefreshCommand = new AsyncRelayCommand(LoadAsync);
        UninstallCommand = new AsyncRelayCommand(UninstallAsync);
        AnalyzeLeftoversCommand = new AsyncRelayCommand(AnalyzeLeftoversAsync);
    }

    /// <inheritdoc />
    public override string Key => "uninstaller";

    /// <inheritdoc />
    public override string Title => "Software Uninstaller";

    /// <inheritdoc />
    public override string Subtitle => "Every registered application, removed through its own uninstaller";

    /// <inheritdoc />
    public override string Glyph => "\uE74D";

    /// <summary>Filtered applications.</summary>
    public ObservableCollection<InstalledApplication> Applications { get; }

    /// <summary>Leftover candidates for the selected application.</summary>
    public ObservableCollection<LeftoverCandidate> Leftovers { get; }

    /// <summary>Selected application.</summary>
    public InstalledApplication? SelectedApplication
    {
        get => _selected;
        set => SetProperty(ref _selected, value);
    }

    /// <summary>Search filter.</summary>
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                ApplyFilter();
            }
        }
    }

    /// <summary>Uses the quiet uninstall command when the product registered one.</summary>
    public bool Silent
    {
        get => _silent;
        set => SetProperty(ref _silent, value);
    }

    /// <summary>Shows entries flagged as system components.</summary>
    public bool IncludeSystemComponents
    {
        get => _includeSystemComponents;
        set
        {
            if (SetProperty(ref _includeSystemComponents, value))
            {
                ApplyFilter();
            }
        }
    }

    /// <summary>Summary text.</summary>
    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    /// <summary>Reloads the inventory.</summary>
    public IAsyncRelayCommand RefreshCommand { get; }

    /// <summary>Uninstalls the selected application.</summary>
    public IAsyncRelayCommand UninstallCommand { get; }

    /// <summary>Analyses leftovers for the selected application.</summary>
    public IAsyncRelayCommand AnalyzeLeftoversCommand { get; }

    /// <inheritdoc />
    public override async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        if (_all.Count > 0)
        {
            return;
        }

        await RefreshAsync(cancellationToken).ConfigureAwait(true);
    }

    private async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        await RunGuardedAsync(async () =>
        {
            var applications = await _inventory.GetInstalledApplicationsAsync(cancellationToken).ConfigureAwait(true);
            _all.Clear();
            _all.AddRange(applications);
            ApplyFilter();
            Summary = $"{_all.Count:N0} installed application(s) found across the registry and MSIX inventory.";
        }).ConfigureAwait(true);
    }

    private void ApplyFilter()
    {
        var query = SearchText?.Trim() ?? string.Empty;
        var filtered = _all
            .Where(a => IncludeSystemComponents || !a.IsSystemComponent)
            .Where(a => query.Length == 0
                || a.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (a.Publisher?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
            .OrderBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase);

        Applications.Clear();
        foreach (var application in filtered)
        {
            Applications.Add(application);
        }
    }

    private async Task UninstallAsync()
    {
        if (SelectedApplication is null)
        {
            Summary = "Select an application first.";
            return;
        }

        var application = SelectedApplication;
        var command = string.IsNullOrWhiteSpace(application.UninstallString)
            ? "no registered uninstall command"
            : application.UninstallString;

        var confirmed = _dialogs.Confirm(
            "Uninstall " + application.DisplayName + "?",
            $"Windows will run this command:\n\n{command}\n\nThe uninstaller's own window opens and you complete the removal there. "
            + "Afterwards CleanX WIN can list leftover files and registry references for review.",
            "Run uninstaller",
            destructive: true);

        if (!confirmed)
        {
            return;
        }

        await RunGuardedAsync(async () =>
        {
            var outcome = await _uninstaller.UninstallAsync(new UninstallRequest
            {
                Application = application,
                UserConfirmed = true,
                Silent = Silent,
            }).ConfigureAwait(true);

            Leftovers.Clear();
            foreach (var leftover in outcome.Leftovers)
            {
                Leftovers.Add(leftover);
            }

            Summary = outcome.Message;
            _toasts.Show("Uninstaller", outcome.Started ? "Uninstaller started." : outcome.Message,
                outcome.Started ? FindingSeverity.Informational : FindingSeverity.Medium);
        }).ConfigureAwait(true);
    }

    private async Task AnalyzeLeftoversAsync()
    {
        if (SelectedApplication is null)
        {
            Summary = "Select an application first.";
            return;
        }

        await RunGuardedAsync(async () =>
        {
            var leftovers = await _uninstaller.FindLeftoversAsync(SelectedApplication).ConfigureAwait(true);
            Leftovers.Clear();
            foreach (var leftover in leftovers)
            {
                Leftovers.Add(leftover);
            }

            Summary = leftovers.Count == 0
                ? "No leftover candidates were found for this application."
                : $"{leftovers.Count} leftover candidate(s), {Humanize.Bytes(leftovers.Sum(l => l.SizeBytes))}. Review each item; nothing is removed automatically.";
        }).ConfigureAwait(true);
    }
}
