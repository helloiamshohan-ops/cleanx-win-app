namespace CleanXWIN.App.ViewModels;

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using CleanXWIN.App.Services;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using CleanXWIN.Shared;

/// <summary>A rectangle in the treemap.</summary>
public sealed class TreemapRect
{
    public double X { get; init; }
    public double Y { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }
    public string Label { get; init; } = string.Empty;
    public string SizeText { get; init; } = string.Empty;
    public string Fill { get; init; } = "#22D3EE";
    public string Border { get; init; } = "#0B1120";
}

/// <summary>
/// Disk Analyzer: drive selection, asynchronous folder analysis with cancellation, a treemap of the
/// largest folders, the biggest files and the extension distribution. Read-only.
/// </summary>
public sealed class DiskAnalyzerViewModel : PageViewModelBase
{
    private static readonly string[] Palette =
    {
        "#22D3EE", "#0891B2", "#22C55E", "#F59E0B", "#A855F7", "#EF4444", "#38BDF8", "#14B8A6", "#EAB308", "#F472B6",
    };

    private readonly IDiskAnalysisService _diskAnalysis;
    private readonly ISystemInfoService _systemInfo;
    private readonly IFolderPicker _folderPicker;
    private CancellationTokenSource? _cancellation;
    private string _selectedDrive = string.Empty;
    private int _maxDepth = 3;
    private string _summary = "Select a folder and run the analysis. Nothing is deleted from this page.";
    private string _totalSizeText = "-";
    private string _durationText = "-";

    public DiskAnalyzerViewModel(
        IDiskAnalysisService diskAnalysis,
        ISystemInfoService systemInfo,
        IFolderPicker folderPicker)
    {
        _diskAnalysis = diskAnalysis ?? throw new ArgumentNullException(nameof(diskAnalysis));
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
        _folderPicker = folderPicker ?? throw new ArgumentNullException(nameof(folderPicker));

        Drives = new ObservableCollection<string>();
        Treemap = new ObservableCollection<TreemapRect>();
        LargestFiles = new ObservableCollection<DiscoveredFile>();
        Extensions = new ObservableCollection<ExtensionStat>();
        FolderRows = new ObservableCollection<DiskNode>();

        AnalyzeCommand = new AsyncRelayCommand(AnalyzeAsync);
        BrowseCommand = new RelayCommand(Browse);
        CancelCommand = new RelayCommand(Cancel, () => IsBusy);
    }

    /// <inheritdoc />
    public override string Key => "disk-analyzer";

    /// <inheritdoc />
    public override string Title => "Disk Analyzer";

    /// <inheritdoc />
    public override string Subtitle => "Understand where storage is really used";

    /// <inheritdoc />
    public override string Glyph => "\uE9D9";

    /// <summary>Available roots.</summary>
    public ObservableCollection<string> Drives { get; }

    /// <summary>Treemap rectangles for the top folders.</summary>
    public ObservableCollection<TreemapRect> Treemap { get; }

    /// <summary>Largest files.</summary>
    public ObservableCollection<DiscoveredFile> LargestFiles { get; }

    /// <summary>Extension distribution.</summary>
    public ObservableCollection<ExtensionStat> Extensions { get; }

    /// <summary>Top folders of the analysed tree.</summary>
    public ObservableCollection<DiskNode> FolderRows { get; }

    /// <summary>Selected root path.</summary>
    public string SelectedDrive
    {
        get => _selectedDrive;
        set => SetProperty(ref _selectedDrive, value);
    }

    /// <summary>Maximum recursion depth.</summary>
    public int MaxDepth
    {
        get => _maxDepth;
        set => SetProperty(ref _maxDepth, Math.Clamp(value, 1, 6));
    }

    /// <summary>Summary text.</summary>
    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    /// <summary>Total analysed size.</summary>
    public string TotalSizeText
    {
        get => _totalSizeText;
        private set => SetProperty(ref _totalSizeText, value);
    }

    /// <summary>Analysis duration.</summary>
    public string DurationText
    {
        get => _durationText;
        private set => SetProperty(ref _durationText, value);
    }

    /// <summary>Runs the analysis.</summary>
    public IAsyncRelayCommand AnalyzeCommand { get; }

    /// <summary>Picks a folder.</summary>
    public IRelayCommand BrowseCommand { get; }

    /// <summary>Cancels the analysis.</summary>
    public IRelayCommand CancelCommand { get; }

    /// <inheritdoc />
    public override async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        await RunGuardedAsync(async () =>
        {
            var snapshot = await _systemInfo.GetSnapshotAsync(cancellationToken).ConfigureAwait(true);

            Drives.Clear();
            foreach (var disk in snapshot.Disks.Where(d => d.IsReady && !d.IsRemovable))
            {
                Drives.Add(disk.Name);
            }

            if (Drives.Count == 0)
            {
                foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady))
                {
                    Drives.Add(drive.Name);
                }
            }

            if (string.IsNullOrWhiteSpace(SelectedDrive))
            {
                SelectedDrive = Drives.FirstOrDefault() ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            }
        }).ConfigureAwait(true);
    }

    private void Browse()
    {
        var picked = _folderPicker.Pick("Select a folder to analyse", SelectedDrive);
        if (!string.IsNullOrWhiteSpace(picked))
        {
            SelectedDrive = picked;
        }
    }

    private async Task AnalyzeAsync()
    {
        if (string.IsNullOrWhiteSpace(SelectedDrive))
        {
            Summary = "Select a folder first.";
            return;
        }

        _cancellation?.Dispose();
        _cancellation = new CancellationTokenSource();

        await RunGuardedAsync(async () =>
        {
            Summary = "Analysing...";

            var result = await _diskAnalysis.AnalyzeAsync(SelectedDrive, MaxDepth, null, _cancellation.Token).ConfigureAwait(true);

            TotalSizeText = Humanize.Bytes(result.TotalBytes);
            DurationText = Humanize.Duration(result.Duration);

            Treemap.Clear();
            if (result.Root is not null)
            {
                BuildTreemap(result.Root);
            }

            LargestFiles.Clear();
            foreach (var file in result.LargestFiles.Take(100))
            {
                LargestFiles.Add(file);
            }

            Extensions.Clear();
            foreach (var extension in result.Extensions)
            {
                Extensions.Add(extension);
            }

            FolderRows.Clear();
            if (result.Root is not null)
            {
                foreach (var child in result.Root.Children.OrderByDescending(c => c.SizeBytes))
                {
                    FolderRows.Add(child);
                }
            }

            Summary = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "{0:N0} file(s) in {1:N0} folder(s). {2} unreadable location(s) were skipped.",
                result.TotalFiles,
                result.TotalFolders,
                result.Errors.Count);
        }).ConfigureAwait(true);
    }

    private void BuildTreemap(DiskNode root)
    {
        var children = root.Children.OrderByDescending(c => c.SizeBytes).Take(12).ToList();
        var total = children.Sum(c => (double)c.SizeBytes);
        if (total <= 0)
        {
            return;
        }

        const double canvasWidth = 900;
        const double canvasHeight = 340;
        var currentX = 0.0;
        var index = 0;

        foreach (var child in children)
        {
            var share = child.SizeBytes / total;
            var width = Math.Max(70, canvasWidth * share);
            if (currentX + width > canvasWidth)
            {
                width = Math.Max(60, canvasWidth - currentX);
            }

            if (width <= 1)
            {
                break;
            }

            Treemap.Add(new TreemapRect
            {
                X = currentX,
                Y = 0,
                Width = width,
                Height = canvasHeight,
                Label = child.Name,
                SizeText = Humanize.Bytes(child.SizeBytes),
                Fill = Palette[index % Palette.Length],
            });

            currentX += width;
            index++;

            if (currentX >= canvasWidth)
            {
                break;
            }
        }
    }

    private void Cancel()
    {
        _cancellation?.Cancel();
        Summary = "Cancelling...";
    }
}
