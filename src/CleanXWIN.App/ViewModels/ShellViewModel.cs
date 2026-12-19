namespace CleanXWIN.App.ViewModels;

using System.Collections.ObjectModel;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CleanXWIN.App.Services;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>One entry in the left navigation rail.</summary>
public sealed class NavigationItem
{
    public required string Key { get; init; }
    public required string Title { get; init; }
    public required string Glyph { get; init; }
    public required PageViewModelBase Page { get; init; }
}

/// <summary>
/// Application shell: owns the navigation rail, the current page, the status bar and toasts.
/// </summary>
public sealed partial class ShellViewModel : ObservableObject
{
    private readonly IReadOnlyList<PageViewModelBase> _pages;
    private readonly ISettingsService _settings;
    private readonly ToastService _toasts;
    private readonly NavigationState _navigation;
    private readonly IUiDispatcher _dispatcher;
    private NavigationItem? _selected;
    private PageViewModelBase? _currentPage;
    private string _statusText = "Ready";
    private CancellationTokenSource? _pageLoadCancellation;

    public ShellViewModel(
        IEnumerable<PageViewModelBase> pages,
        ISettingsService settings,
        ToastService toasts,
        NavigationState navigation,
        IUiDispatcher dispatcher)
    {
        _pages = pages?.ToList() ?? throw new ArgumentNullException(nameof(pages));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(settings));
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));

        NavigationItems = new ObservableCollection<NavigationItem>(
            _pages.Select(p => new NavigationItem { Key = p.Key, Title = p.Title, Glyph = p.Glyph, Page = p }));

        Toasts = new ObservableCollection<ToastMessage>();

        _toasts.ToastRequested += (_, toast) => ShowToast(toast);
        _navigation.NavigationRequested += (_, key) => NavigateTo(key);

        Version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
        _selected = NavigationItems.FirstOrDefault();
        _currentPage = _selected?.Page;
    }

    /// <summary>All navigation entries.</summary>
    public ObservableCollection<NavigationItem> NavigationItems { get; }

    /// <summary>Currently displayed toasts.</summary>
    public ObservableCollection<ToastMessage> Toasts { get; }

    /// <summary>Application version string.</summary>
    public string Version { get; }

    /// <summary>True when the process runs with administrator rights.</summary>
    public bool IsElevated => ElevatedFlag.Value;

    private static readonly Lazy<bool> ElevatedFlag = new(() =>
    {
        try
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(identity)
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch (Exception)
        {
            return false;
        }
    });

    /// <summary>Elevation badge text.</summary>
    public string ElevationText => IsElevated ? "Administrator" : "Standard user";

    /// <summary>Selected navigation entry.</summary>
    public NavigationItem? Selected
    {
        get => _selected;
        set
        {
            if (!SetProperty(ref _selected, value) || value is null)
            {
                return;
            }

            _ = ActivateAsync(value.Page);
        }
    }

    /// <summary>Page currently hosted by the content area.</summary>
    public PageViewModelBase? CurrentPage
    {
        get => _currentPage;
        private set
        {
            if (SetProperty(ref _currentPage, value))
            {
                OnPropertyChanged(nameof(CurrentTitle));
                OnPropertyChanged(nameof(CurrentSubtitle));
            }
        }
    }

    /// <summary>Heading of the current page.</summary>
    public string CurrentTitle => CurrentPage?.Title ?? "CleanX WIN";

    /// <summary>Subtitle of the current page.</summary>
    public string CurrentSubtitle => CurrentPage?.Subtitle ?? string.Empty;

    /// <summary>Status bar text.</summary>
    public string StatusText
    {
        get => _statusText;
        set => SetProperty(ref _statusText, value);
    }

    /// <summary>Navigates to a page by key.</summary>
    [RelayCommand]
    public void NavigateTo(string key)
    {
        var item = NavigationItems.FirstOrDefault(n => string.Equals(n.Key, key, StringComparison.OrdinalIgnoreCase));
        if (item is not null && !ReferenceEquals(item, Selected))
        {
            Selected = item;
        }
    }

    /// <summary>Refreshes the current page.</summary>
    [RelayCommand]
    public async Task RefreshAsync()
    {
        if (CurrentPage is not null)
        {
            await ActivateAsync(CurrentPage).ConfigureAwait(true);
        }
    }

    /// <summary>Initialises settings-dependent state after the window is shown.</summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        StatusText = $"CleanX WIN {Version} - ready";

        var lastPage = _settings.Current.LastSelectedPage;
        if (!string.IsNullOrWhiteSpace(lastPage))
        {
            NavigateTo(lastPage);
        }

        if (Selected is not null)
        {
            await ActivateAsync(Selected.Page, cancellationToken).ConfigureAwait(true);
        }
    }

    private async Task ActivateAsync(PageViewModelBase page, CancellationToken cancellationToken = default)
    {
        CurrentPage = page;
        StatusText = page.Title;

        _pageLoadCancellation?.Cancel();
        _pageLoadCancellation?.Dispose();
        _pageLoadCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        try
        {
            await page.LoadAsync(_pageLoadCancellation.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Navigation cancelled by a newer selection.
        }
        catch (Exception ex)
        {
            StatusText = "Page load failed: " + ex.Message;
        }

        _settings.Current.LastSelectedPage = page.Key;
        try
        {
            await _settings.SaveAsync(_settings.Current, cancellationToken).ConfigureAwait(true);
        }
        catch (Exception)
        {
            // Persisting the last page is a convenience only.
        }
    }

    private void ShowToast(ToastMessage toast)
    {
        _dispatcher.Post(() =>
        {
            Toasts.Insert(0, toast);
            while (Toasts.Count > 3)
            {
                Toasts.RemoveAt(Toasts.Count - 1);
            }

            _ = Task.Delay(TimeSpan.FromSeconds(6)).ContinueWith(
                _ => _dispatcher.Post(() => Toasts.Remove(toast)),
                TaskScheduler.Default);
        });
    }
}
