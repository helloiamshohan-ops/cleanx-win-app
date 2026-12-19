namespace CleanXWIN.App.ViewModels;

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CleanXWIN.App.Services;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using CleanXWIN.Shared;

/// <summary>Selectable privacy category with its impact statement.</summary>
public sealed class PrivacyRow : ObservableObject
{
    private bool _isSelected;
    private string _sizeText = "-";
    private int _files;
    private bool _scanned;

    public PrivacyRow(PrivacyCategory category)
    {
        Category = category;
        _isSelected = category.IsSelectedByDefault && category.IsImplemented;
    }

    public PrivacyCategory Category { get; }

    public string Id => Category.Id;

    public string Title => Category.Title;

    public string Impact => Category.Impact;

    public string Group => Category.Group;

    public bool IsImplemented => Category.IsImplemented;

    public string? UnavailableReason => Category.UnavailableReason;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (!IsImplemented)
            {
                return;
            }

            SetProperty(ref _isSelected, value);
        }
    }

    public string SizeText
    {
        get => _sizeText;
        private set => SetProperty(ref _sizeText, value);
    }

    public int Files
    {
        get => _files;
        private set => SetProperty(ref _files, value);
    }

    public bool Scanned
    {
        get => _scanned;
        private set => SetProperty(ref _scanned, value);
    }

    /// <summary>Applies a scan result to this row.</summary>
    public void Apply(ScanCategory? category)
    {
        if (category is null)
        {
            return;
        }

        Files = category.FilesFound;
        SizeText = category.TotalBytes > 0 ? Humanize.Bytes(category.TotalBytes) : "action only";
        Scanned = true;
    }
}

/// <summary>
/// Privacy Cleaner: transparent, per-category control. Cookies, sessions, saved passwords and
/// payment data are never offered and are never removed.
/// </summary>
public sealed class PrivacyViewModel : PageViewModelBase
{
    private readonly IPrivacyService _privacy;
    private readonly IDialogService _dialogs;
    private readonly ToastService _toasts;
    private ScanResult? _scan;
    private string _summary = "Select the history you want to remove, then scan.";

    public PrivacyViewModel(IPrivacyService privacy, IDialogService dialogs, ToastService toasts)
    {
        _privacy = privacy ?? throw new ArgumentNullException(nameof(privacy));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));

        Rows = new ObservableCollection<PrivacyRow>();
        foreach (var category in _privacy.GetCategories())
        {
            Rows.Add(new PrivacyRow(category));
        }

        ScanCommand = new AsyncRelayCommand(ScanAsync);
        CleanCommand = new AsyncRelayCommand(CleanAsync);
    }

    /// <inheritdoc />
    public override string Key => "privacy";

    /// <inheritdoc />
    public override string Title => "Privacy Cleaner";

    /// <inheritdoc />
    public override string Subtitle => "Remove local history and caches - never credentials or sessions";

    /// <inheritdoc />
    public override string Glyph => "\uE72E";

    /// <summary>Privacy categories.</summary>
    public ObservableCollection<PrivacyRow> Rows { get; }

    /// <summary>Summary text.</summary>
    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    /// <summary>Scans the selected categories.</summary>
    public IAsyncRelayCommand ScanCommand { get; }

    /// <summary>Cleans the selected categories.</summary>
    public IAsyncRelayCommand CleanCommand { get; }

    private async Task ScanAsync()
    {
        var selected = Rows.Where(r => r.IsSelected).Select(r => r.Id).ToList();
        if (selected.Count == 0)
        {
            Summary = "Select at least one category first.";
            return;
        }

        await RunGuardedAsync(async () =>
        {
            _scan = await _privacy.ScanAsync(selected, null, CancellationToken.None).ConfigureAwait(true);

            foreach (var row in Rows)
            {
                row.Apply(_scan.FindCategory(row.Id));
            }

            Summary = $"Scan finished: {Humanize.Bytes(_scan.TotalBytes)} of file-based history detected. Registry, clipboard and DNS actions report no byte size.";
        }).ConfigureAwait(true);
    }

    private async Task CleanAsync()
    {
        var selected = Rows.Where(r => r.IsSelected).Select(r => r.Id).ToList();
        if (selected.Count == 0)
        {
            Summary = "Select at least one category first.";
            return;
        }

        var confirmed = _dialogs.Confirm(
            "Clean selected privacy data?",
            "The selected history categories will be cleared. File-based data is moved to quarantine so it can be restored; "
            + "registry history is backed up first. Cookies, sessions, passwords and payment data are never touched.",
            "Clean privacy data",
            destructive: false);

        if (!confirmed)
        {
            return;
        }

        await RunGuardedAsync(async () =>
        {
            var scan = _scan ?? await _privacy.ScanAsync(selected, null, CancellationToken.None).ConfigureAwait(true);
            var result = await _privacy.CleanAsync(scan, selected, userAuthorized: true, progress: null, CancellationToken.None).ConfigureAwait(true);

            Summary =
                $"{result.Succeeded} operation(s) succeeded, {result.Failed} failed. "
                + $"{Humanize.Bytes(result.RecoveredBytes)} of file data was quarantined.";

            _toasts.Show("Privacy cleanup", Summary, result.Failed > 0 ? FindingSeverity.Medium : FindingSeverity.Informational);
        }).ConfigureAwait(true);
    }
}
