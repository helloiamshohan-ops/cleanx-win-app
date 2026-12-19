namespace CleanXWIN.App.ViewModels;

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CleanXWIN.App.Services;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using CleanXWIN.Modules.SmartCleaner;
using CleanXWIN.Shared;

/// <summary>Read-only summary row for a scanned category.</summary>
public sealed class ScanSummaryRow : ObservableObject
{
    private readonly ScanCategory _category;

    public ScanSummaryRow(ScanCategory category)
    {
        _category = category;
    }

    public string Title => _category.Title;
    public string Description => _category.Description;
    public string Group => _category.Group;
    public SafetyLevel Safety => _category.SafetyLevel;
    public string Status => _category.Status.ToString();
    public string? StatusDetail => _category.StatusDetail;
    public string SizeText => Humanize.Bytes(_category.TotalBytes);
    public int Files => _category.FilesFound;
    public bool HasFindings => _category.TotalBytes > 0;
}

/// <summary>
/// Smart Scan: a single-action scan across every default category. It measures real files and hands
/// the result to the Smart Cleaner page; it never removes anything itself.
/// </summary>
public sealed class SmartScanViewModel : PageViewModelBase
{
    private readonly SmartCleanService _smartClean;
    private readonly ICategoryCatalog _catalog;
    private readonly ISettingsService _settings;
    private readonly ScanSessionState _session;
    private readonly NavigationState _navigation;
    private readonly ToastService _toasts;
    private CancellationTokenSource? _cancellation;
    private double _progress;
    private string _progressText = "Ready to scan";
    private string _currentPath = string.Empty;
    private long _detectedBytes;
    private int _detectedFiles;

    public SmartScanViewModel(
        SmartCleanService smartClean,
        ICategoryCatalog catalog,
        ISettingsService settings,
        ScanSessionState session,
        NavigationState navigation,
        ToastService toasts)
    {
        _smartClean = smartClean ?? throw new ArgumentNullException(nameof(smartClean));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));

        Rows = new ObservableCollection<ScanSummaryRow>();
        ScanCommand = new AsyncRelayCommand(ScanAsync);
        CancelCommand = new RelayCommand(Cancel, () => IsBusy);
        ReviewCommand = new RelayCommand(() => _navigation.Request("smart-cleaner"), () => Rows.Count > 0);
    }

    /// <inheritdoc />
    public override string Key => "smart-scan";

    /// <inheritdoc />
    public override string Title => "Smart Scan";

    /// <inheritdoc />
    public override string Subtitle => "One action that inspects every supported maintenance category";

    /// <inheritdoc />
    public override string Glyph => "\uE721";

    /// <summary>Per-category measurements.</summary>
    public ObservableCollection<ScanSummaryRow> Rows { get; }

    /// <summary>Scan progress between 0 and 1.</summary>
    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, value);
    }

    /// <summary>Progress description.</summary>
    public string ProgressText
    {
        get => _progressText;
        private set => SetProperty(ref _progressText, value);
    }

    /// <summary>File currently being inspected.</summary>
    public string CurrentPath
    {
        get => _currentPath;
        private set => SetProperty(ref _currentPath, value);
    }

    /// <summary>Total bytes detected by the last scan.</summary>
    public string DetectedSize => Humanize.Bytes(_detectedBytes);

    /// <summary>Total files detected by the last scan.</summary>
    public int DetectedFiles => _detectedFiles;

    /// <summary>True when a scan produced results.</summary>
    public bool HasResults => Rows.Count > 0;

    /// <summary>Starts a scan.</summary>
    public IAsyncRelayCommand ScanCommand { get; }

    /// <summary>Cancels the running scan.</summary>
    public IRelayCommand CancelCommand { get; }

    /// <summary>Opens the Smart Cleaner with the current results.</summary>
    public IRelayCommand ReviewCommand { get; }

    private async Task ScanAsync()
    {
        _cancellation?.Dispose();
        _cancellation = new CancellationTokenSource();

        await RunGuardedAsync(async () =>
        {
            var categories = _catalog.CreateCategories()
                .Where(c => c.SelectedByDefault)
                .Select(c => c.Id)
                .ToList();

            var request = new ScanRequest
            {
                CategoryIds = categories,
                IncludeCautionCategories = _settings.Current.IncludeCautionCategoriesByDefault,
                MaxItemsPerCategory = _settings.Current.ScanMaxItemsPerCategory,
            };

            var progress = new Progress<ScanProgress>(p =>
            {
                CurrentPath = p.CurrentPath ?? string.Empty;
                if (p.PercentOfCategory is { } percent)
                {
                    Progress = Math.Clamp(percent, 0, 1);
                }

                ProgressText = $"Inspecting {p.CategoryId} - {p.FilesProcessed:N0} file(s), {Humanize.Bytes(p.BytesDiscovered)}";
            });

            ProgressText = "Scanning...";
            var result = await _smartClean.ScanAsync(request, progress, _cancellation.Token).ConfigureAwait(true);

            Rows.Clear();
            foreach (var category in result.Categories.OrderByDescending(c => c.TotalBytes))
            {
                Rows.Add(new ScanSummaryRow(category));
            }

            _detectedBytes = result.TotalBytes;
            _detectedFiles = result.TotalFiles;
            OnPropertyChanged(nameof(DetectedSize));
            OnPropertyChanged(nameof(DetectedFiles));
            OnPropertyChanged(nameof(HasResults));

            Progress = 1;
            ProgressText = result.IsCancelled
                ? "Scan cancelled."
                : $"Scan finished in {Humanize.Duration(result.Duration)} - {DetectedSize} detected in {DetectedFiles:N0} file(s).";

            _session.SetScanResult(result);

            if (result.Errors.Count > 0)
            {
                _toasts.Show("Scan finished with notes", string.Join(" ", result.Errors.Take(2)), FindingSeverity.Medium);
            }
        },
        "Scan complete.").ConfigureAwait(true);
    }

    private void Cancel()
    {
        _cancellation?.Cancel();
        ProgressText = "Cancelling...";
    }
}
