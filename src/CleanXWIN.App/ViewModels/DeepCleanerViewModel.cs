namespace CleanXWIN.App.ViewModels;

using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using CleanXWIN.App.Services;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using CleanXWIN.Shared;

/// <summary>One deep-analysis mode.</summary>
public sealed class DeepMode
{
    public required string Key { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }

    /// <summary>True when the mode needs a folder to analyse.</summary>
    public bool NeedsRoot { get; init; } = true;
}

/// <summary>
/// Deep Cleaner: read-only discovery of large files, duplicates, empty folders, old files, broken
/// shortcuts, installers and leftover application data. Nothing is deleted from this page.
/// </summary>
public sealed class DeepCleanerViewModel : PageViewModelBase
{
    private readonly IDeepCleanService _deepCleaner;
    private readonly IFolderPicker _folderPicker;
    private readonly ToastService _toasts;
    private CancellationTokenSource? _cancellation;
    private DeepMode? _selectedMode;
    private string _rootPath;
    private string _summary = "Choose an analysis, then run it. Results are read-only.";
    private long _minimumSizeMb = 250;
    private int _olderThanDays = 180;

    public DeepCleanerViewModel(IDeepCleanService deepCleaner, IFolderPicker folderPicker, ToastService toasts)
    {
        _deepCleaner = deepCleaner ?? throw new ArgumentNullException(nameof(deepCleaner));
        _folderPicker = folderPicker ?? throw new ArgumentNullException(nameof(folderPicker));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));

        _rootPath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        Modes = new ObservableCollection<DeepMode>
        {
            new() { Key = "large", Title = "Large files", Description = "Files above the size threshold, largest first." },
            new() { Key = "duplicates", Title = "Duplicate files", Description = "Files with identical content, proven with SHA-256." },
            new() { Key = "empty", Title = "Empty folders", Description = "Folders that contain nothing at all." },
            new() { Key = "old", Title = "Old files", Description = "Files not modified for the selected number of days." },
            new() { Key = "shortcuts", Title = "Broken shortcuts", Description = "Shortcuts whose target no longer resolves." },
            new() { Key = "installers", Title = "Old installers", Description = "Setup packages older than 30 days." },
            new() { Key = "leftovers", Title = "Application leftovers", Description = "Local app-data folders that match no installed application.", NeedsRoot = false },
        };

        _selectedMode = Modes[0];

        Files = new ObservableCollection<DiscoveredFile>();
        Duplicates = new ObservableCollection<DuplicateGroup>();
        EmptyFolders = new ObservableCollection<string>();

        RunCommand = new AsyncRelayCommand(RunAsync);
        BrowseCommand = new RelayCommand(Browse);
        CancelCommand = new RelayCommand(Cancel, () => IsBusy);
    }

    /// <inheritdoc />
    public override string Key => "deep-cleaner";

    /// <inheritdoc />
    public override string Title => "Deep Cleaner";

    /// <inheritdoc />
    public override string Subtitle => "Find large, duplicate, old and leftover data without deleting anything";

    /// <inheritdoc />
    public override string Glyph => "\uE90F";

    /// <summary>Available analyses.</summary>
    public ObservableCollection<DeepMode> Modes { get; }

    /// <summary>Files discovered by the last analysis.</summary>
    public ObservableCollection<DiscoveredFile> Files { get; }

    /// <summary>Duplicate groups discovered by the last analysis.</summary>
    public ObservableCollection<DuplicateGroup> Duplicates { get; }

    /// <summary>Empty folders discovered by the last analysis.</summary>
    public ObservableCollection<string> EmptyFolders { get; }

    /// <summary>Selected analysis.</summary>
    public DeepMode? SelectedMode
    {
        get => _selectedMode;
        set
        {
            if (SetProperty(ref _selectedMode, value))
            {
                OnPropertyChanged(nameof(NeedsRoot));
                Files.Clear();
                Duplicates.Clear();
                EmptyFolders.Clear();
                Summary = value is null ? string.Empty : value.Description;
            }
        }
    }

    /// <summary>True when the selected analysis needs a root folder.</summary>
    public bool NeedsRoot => SelectedMode?.NeedsRoot ?? true;

    /// <summary>Root folder to analyse.</summary>
    public string RootPath
    {
        get => _rootPath;
        set => SetProperty(ref _rootPath, value);
    }

    /// <summary>Minimum size in megabytes for the large-file analysis.</summary>
    public long MinimumSizeMb
    {
        get => _minimumSizeMb;
        set => SetProperty(ref _minimumSizeMb, Math.Max(1, value));
    }

    /// <summary>Age threshold in days for the old-file analysis.</summary>
    public int OlderThanDays
    {
        get => _olderThanDays;
        set => SetProperty(ref _olderThanDays, Math.Max(1, value));
    }

    /// <summary>Outcome summary.</summary>
    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    /// <summary>True when duplicate results are displayed.</summary>
    public bool ShowDuplicates => SelectedMode?.Key == "duplicates";

    /// <summary>True when empty-folder results are displayed.</summary>
    public bool ShowEmptyFolders => SelectedMode?.Key == "empty";

    /// <summary>True when a file list is displayed.</summary>
    public bool ShowFiles => SelectedMode?.Key is "large" or "old" or "shortcuts" or "installers" or "leftovers";

    /// <summary>Total size of the current file list.</summary>
    public string TotalSizeText => Humanize.Bytes(Files.Sum(f => f.SizeBytes));

    /// <summary>Runs the selected analysis.</summary>
    public IAsyncRelayCommand RunCommand { get; }

    /// <summary>Picks a folder.</summary>
    public IRelayCommand BrowseCommand { get; }

    /// <summary>Cancels the analysis.</summary>
    public IRelayCommand CancelCommand { get; }

    private void Browse()
    {
        var picked = _folderPicker.Pick("Select a folder to analyse", RootPath);
        if (!string.IsNullOrWhiteSpace(picked))
        {
            RootPath = picked;
        }
    }

    private async Task RunAsync()
    {
        if (SelectedMode is null)
        {
            return;
        }

        _cancellation?.Dispose();
        _cancellation = new CancellationTokenSource();

        Files.Clear();
        Duplicates.Clear();
        EmptyFolders.Clear();
        OnPropertyChanged(nameof(ShowDuplicates));
        OnPropertyChanged(nameof(ShowEmptyFolders));
        OnPropertyChanged(nameof(ShowFiles));

        await RunGuardedAsync(async () =>
        {
            var token = _cancellation.Token;
            var progress = new Progress<ScanProgress>(p =>
            {
                if (p.FilesProcessed > 0)
                {
                    Summary = $"Working... {p.FilesProcessed:N0} item(s) inspected";
                }
            });

            switch (SelectedMode.Key)
            {
                case "large":
                {
                    var files = await _deepCleaner.FindLargeFilesAsync(RootPath, MinimumSizeMb * 1024 * 1024, progress, token).ConfigureAwait(true);
                    foreach (var file in files)
                    {
                        Files.Add(file);
                    }

                    Summary = $"{files.Count:N0} file(s) above {MinimumSizeMb} MB, totalling {TotalSizeText}.";
                    break;
                }

                case "duplicates":
                {
                    var result = await _deepCleaner.FindDuplicatesAsync(RootPath, 1024 * 1024, progress, token).ConfigureAwait(true);
                    foreach (var group in result.Groups.OrderByDescending(g => g.PotentialSavings))
                    {
                        Duplicates.Add(group);
                    }

                    Summary =
                        $"{result.Groups.Count:N0} duplicate group(s) across {result.FilesInspected:N0} inspected file(s). "
                        + $"Potential savings {Humanize.Bytes(result.PotentialSavingsBytes)}. Nothing was removed - duplicates are never deleted automatically.";
                    break;
                }

                case "empty":
                {
                    var folders = await _deepCleaner.FindEmptyFoldersAsync(RootPath, progress, token).ConfigureAwait(true);
                    foreach (var folder in folders)
                    {
                        EmptyFolders.Add(folder);
                    }

                    Summary = $"{folders.Count:N0} empty folder(s) found. Review them before removing anything.";
                    break;
                }

                case "old":
                {
                    var files = await _deepCleaner.FindOldFilesAsync(RootPath, OlderThanDays, progress, token).ConfigureAwait(true);
                    foreach (var file in files)
                    {
                        Files.Add(file);
                    }

                    Summary = $"{files.Count:N0} file(s) older than {OlderThanDays} day(s), totalling {TotalSizeText}.";
                    break;
                }

                case "shortcuts":
                {
                    var files = await _deepCleaner.FindBrokenShortcutsAsync(RootPath, token).ConfigureAwait(true);
                    foreach (var file in files)
                    {
                        Files.Add(file);
                    }

                    Summary = $"{files.Count:N0} shortcut(s) could not be resolved.";
                    break;
                }

                case "installers":
                {
                    var files = await _deepCleaner.FindInstallerFilesAsync(RootPath, progress, token).ConfigureAwait(true);
                    foreach (var file in files)
                    {
                        Files.Add(file);
                    }

                    Summary = $"{files.Count:N0} old installer(s), totalling {TotalSizeText}.";
                    break;
                }

                case "leftovers":
                {
                    var files = await _deepCleaner.FindLeftoverApplicationFilesAsync(token).ConfigureAwait(true);
                    foreach (var file in files)
                    {
                        Files.Add(file);
                    }

                    Summary = $"{files.Count:N0} candidate folder(s), totalling {TotalSizeText}. These are hints, not verdicts.";
                    break;
                }
            }

            OnPropertyChanged(nameof(ShowDuplicates));
            OnPropertyChanged(nameof(ShowEmptyFolders));
            OnPropertyChanged(nameof(ShowFiles));
            OnPropertyChanged(nameof(TotalSizeText));
        }).ConfigureAwait(true);
    }

    private void Cancel()
    {
        _cancellation?.Cancel();
        Summary = "Cancelling...";
    }

    /// <summary>Formats a duplicate group for display.</summary>
    public static string DescribeGroup(DuplicateGroup group) => string.Format(
        CultureInfo.InvariantCulture,
        "{0} copies - {1} each",
        group.Files.Count,
        Humanize.Bytes(group.SizeBytes));
}
