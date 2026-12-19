namespace CleanXWIN.App.ViewModels;

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CleanXWIN.App.Services;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using CleanXWIN.Modules.SmartCleaner;
using CleanXWIN.Shared;

/// <summary>Selectable cleaner category row.</summary>
public sealed class CleanerCategoryRow : ObservableObject
{
    private bool _isSelected;

    public CleanerCategoryRow(ScanCategory category, bool selected)
    {
        Category = category;
        _isSelected = selected && category.SafetyLevel != SafetyLevel.Risky;
    }

    public ScanCategory Category { get; }

    public string Id => Category.Id;

    public string Title => Category.Title;

    public string Description => Category.Description;

    public string Group => Category.Group;

    public SafetyLevel Safety => Category.SafetyLevel;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (Category.SafetyLevel == SafetyLevel.Risky)
            {
                return;
            }

            SetProperty(ref _isSelected, value);
        }
    }

    public string SizeText => Humanize.Bytes(Category.TotalBytes);

    public int Files => Category.FilesFound;

    public string StatusText => Category.Status switch
    {
        CategoryScanStatus.Completed => Category.TotalBytes > 0 ? SizeText : "Nothing found",
        CategoryScanStatus.Skipped => "Skipped",
        CategoryScanStatus.Failed => "Failed",
        CategoryScanStatus.Cancelled => "Cancelled",
        _ => "Not scanned",
    };

    /// <summary>Refreshes the displayed values after a scan.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(SizeText));
        OnPropertyChanged(nameof(Files));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(Category));
    }
}

/// <summary>
/// Smart Cleaner: shows what a scan found per category, lets the user choose categories, requires a
/// confirmation dialog, then moves the approved files into quarantine.
/// </summary>
public sealed class SmartCleanerViewModel : PageViewModelBase
{
    private readonly SmartCleanService _smartClean;
    private readonly ICategoryCatalog _catalog;
    private readonly ISettingsService _settings;
    private readonly ScanSessionState _session;
    private readonly IDialogService _dialogs;
    private readonly ToastService _toasts;
    private CancellationTokenSource? _cancellation;
    private ScanResult? _scan;
    private CleanerCategoryRow? _activeCategory;
    private string _summaryText = "Run a scan to see what can be removed.";
    private double _progress;

    public SmartCleanerViewModel(
        SmartCleanService smartClean,
        ICategoryCatalog catalog,
        ISettingsService settings,
        ScanSessionState session,
        IDialogService dialogs,
        ToastService toasts)
    {
        _smartClean = smartClean ?? throw new ArgumentNullException(nameof(smartClean));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));

        Categories = new ObservableCollection<CleanerCategoryRow>();
        Items = new ObservableCollection<ScanItemRow>();

        _session.ScanCompleted += (_, result) => ApplyScanResult(result);

        ScanCommand = new AsyncRelayCommand(ScanAsync);
        CleanCommand = new AsyncRelayCommand(CleanAsync);
        CancelCommand = new RelayCommand(Cancel, () => IsBusy);
        SelectAllCommand = new RelayCommand(() => SetSelection(true));
        SelectNoneCommand = new RelayCommand(() => SetSelection(false));

        BuildRows();
    }

    /// <inheritdoc />
    public override string Key => "smart-cleaner";

    /// <inheritdoc />
    public override string Title => "Smart Cleaner";

    /// <inheritdoc />
    public override string Subtitle => "Review every category before anything is moved to quarantine";

    /// <inheritdoc />
    public override string Glyph => "\uE74D";

    /// <summary>All cleaner categories.</summary>
    public ObservableCollection<CleanerCategoryRow> Categories { get; }

    /// <summary>Files found in the active category.</summary>
    public ObservableCollection<ScanItemRow> Items { get; }

    /// <summary>Category whose items are listed.</summary>
    public CleanerCategoryRow? ActiveCategory
    {
        get => _activeCategory;
        set
        {
            if (SetProperty(ref _activeCategory, value))
            {
                LoadItems();
            }
        }
    }

    /// <summary>Summary of the current selection.</summary>
    public string SummaryText
    {
        get => _summaryText;
        private set => SetProperty(ref _summaryText, value);
    }

    /// <summary>Cleanup progress between 0 and 1.</summary>
    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, value);
    }

    /// <summary>Total size of selected categories.</summary>
    public long SelectedBytes => Categories.Where(c => c.IsSelected).Sum(c => c.Category.TotalBytes);

    /// <summary>Selected size formatted.</summary>
    public string SelectedSizeText => Humanize.Bytes(SelectedBytes);

    /// <summary>Number of selected categories with findings.</summary>
    public int SelectedCategoryCount => Categories.Count(c => c.IsSelected && c.Category.TotalBytes > 0);

    /// <summary>Runs a scan.</summary>
    public IAsyncRelayCommand ScanCommand { get; }

    /// <summary>Starts the cleanup.</summary>
    public IAsyncRelayCommand CleanCommand { get; }

    /// <summary>Cancels the running operation.</summary>
    public IRelayCommand CancelCommand { get; }

    /// <summary>Selects every eligible category.</summary>
    public IRelayCommand SelectAllCommand { get; }

    /// <summary>Clears the selection.</summary>
    public IRelayCommand SelectNoneCommand { get; }

    /// <inheritdoc />
    public override async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        if (_scan is null)
        {
            SummaryText = "Ready. Categories below are exactly what CleanX WIN is allowed to inspect.";
        }

        await Task.CompletedTask.ConfigureAwait(true);
    }

    private void BuildRows()
    {
        Categories.Clear();
        foreach (var category in _catalog.CreateCategories())
        {
            var row = new CleanerCategoryRow(category, category.SelectedByDefault);
            row.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(CleanerCategoryRow.IsSelected))
                {
                    RaiseSelection();
                }
            };

            Categories.Add(row);
        }

        ActiveCategory = Categories.FirstOrDefault();
    }

    private async Task ScanAsync()
    {
        _cancellation?.Dispose();
        _cancellation = new CancellationTokenSource();

        await RunGuardedAsync(async () =>
        {
            var request = new ScanRequest
            {
                CategoryIds = Categories.Select(c => c.Id).ToList(),
                IncludeCautionCategories = true,
                MaxItemsPerCategory = _settings.Current.ScanMaxItemsPerCategory,
            };

            var progress = new Progress<ScanProgress>(p =>
            {
                if (p.PercentOfCategory is { } percent)
                {
                    Progress = Math.Clamp(percent, 0, 1);
                }
            });

            var result = await _smartClean.ScanAsync(request, progress, _cancellation.Token).ConfigureAwait(true);
            ApplyScanResult(result);
            Progress = 1;
        }, "Scan finished.").ConfigureAwait(true);
    }

    private async Task CleanAsync()
    {
        var selected = Categories.Where(c => c.IsSelected).Select(c => c.Id).ToList();
        if (selected.Count == 0)
        {
            SummaryText = "Select at least one category first.";
            return;
        }

        var totalFiles = Categories.Where(c => c.IsSelected).Sum(c => c.Category.FilesFound);
        var totalBytes = SelectedBytes;

        if (totalFiles == 0)
        {
            SummaryText = "Nothing to remove in the selected categories.";
            return;
        }

        var approved = _dialogs.Confirm(
            "Move files to quarantine?",
            $"{totalFiles:N0} file(s) totalling {Humanize.Bytes(totalBytes)} will be moved into the CleanX WIN quarantine. "
            + "They can be restored from Backup & Recovery for as long as the retention period allows. Nothing is deleted permanently.",
            $"Quarantine {Humanize.Bytes(totalBytes)}",
            destructive: false);

        if (!approved)
        {
            SummaryText = "Cleanup cancelled. Nothing was changed.";
            return;
        }

        if (_scan is null)
        {
            SummaryText = "Run a scan first.";
            return;
        }

        _cancellation?.Dispose();
        _cancellation = new CancellationTokenSource();

        await RunGuardedAsync(async () =>
        {
            var result = await _smartClean.CleanAsync(
                _scan,
                selected,
                userAuthorized: true,
                emptyRecycleBin: selected.Contains("recycle-bin", StringComparer.OrdinalIgnoreCase),
                progress: null,
                _cancellation.Token).ConfigureAwait(true);

            SummaryText =
                $"Recovered {Humanize.Bytes(result.RecoveredBytes)} in {result.Succeeded:N0} operation(s). "
                + $"{result.Failed} failed, {result.Skipped} skipped. Failed items are never counted as recovered.";

            _toasts.Show(
                "Cleanup finished",
                $"{Humanize.Bytes(result.RecoveredBytes)} moved to quarantine.",
                result.Failed > 0 ? FindingSeverity.Medium : FindingSeverity.Informational);

            foreach (var category in Categories)
            {
                category.Refresh();
            }

            Items.Clear();
            foreach (var item in result.Results.Take(500))
            {
                Items.Add(new ScanItemRow(item));
            }
        }).ConfigureAwait(true);
    }

    private void ApplyScanResult(ScanResult result)
    {
        _scan = result;

        foreach (var row in Categories)
        {
            var scanned = result.FindCategory(row.Id);
            if (scanned is not null)
            {
                row.Category.Status = scanned.Status;
                row.Category.StatusDetail = scanned.StatusDetail;
                row.Category.OverrideTotalBytes = scanned.OverrideTotalBytes ?? scanned.Items.Where(i => i.IsEligible).Sum(i => i.SizeBytes);
                row.Category.OverrideFileCount = scanned.OverrideFileCount ?? scanned.Items.Count(i => i.IsEligible);
                row.Category.Items.Clear();
                row.Category.Items.AddRange(scanned.Items);
                row.Refresh();
            }
        }

        SummaryText = $"Scan finished: {Humanize.Bytes(result.TotalBytes)} detected in {result.TotalFiles:N0} file(s). Review the selection below.";
        RaiseSelection();
        LoadItems();
    }

    private void LoadItems()
    {
        Items.Clear();
        if (_activeCategory is null)
        {
            return;
        }

        foreach (var item in _activeCategory.Category.Items.Where(i => i.IsEligible).OrderByDescending(i => i.SizeBytes).Take(500))
        {
            Items.Add(new ScanItemRow(item));
        }
    }

    private void SetSelection(bool selected)
    {
        foreach (var row in Categories)
        {
            row.IsSelected = selected;
        }

        RaiseSelection();
    }

    private void RaiseSelection()
    {
        OnPropertyChanged(nameof(SelectedBytes));
        OnPropertyChanged(nameof(SelectedSizeText));
        OnPropertyChanged(nameof(SelectedCategoryCount));
    }

    private void Cancel()
    {
        _cancellation?.Cancel();
        SummaryText = "Cancelling...";
    }
}

/// <summary>Row used by item lists and result lists.</summary>
public sealed class ScanItemRow
{
    public ScanItemRow(ScanItem item)
    {
        Path = item.Path;
        Size = item.SizeBytes;
        LastWrite = item.LastWriteUtc;
        Safety = item.SafetyLevel;
        Eligible = item.IsEligible;
        Detail = item.SkipDetail;
    }

    public ScanItemRow(CleanupItemResult result)
    {
        Path = result.Path;
        Size = result.SizeBytes;
        LastWrite = DateTime.MinValue;
        Eligible = result.Outcome is CleanupItemOutcome.Quarantined or CleanupItemOutcome.Deleted;
        Detail = $"{result.Outcome}: {result.Message}";
    }

    public string Path { get; }

    public long Size { get; }

    public string SizeText => Humanize.Bytes(Size);

    public DateTime LastWrite { get; }

    public string LastWriteText => LastWrite == DateTime.MinValue ? "-" : LastWrite.ToLocalTime().ToString("g");

    public SafetyLevel Safety { get; }

    public bool Eligible { get; }

    public string? Detail { get; }
}
