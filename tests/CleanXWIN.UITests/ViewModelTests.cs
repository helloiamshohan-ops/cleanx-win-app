namespace CleanXWIN.UITests;

using System.IO;

using CleanXWIN.App.Services;
using CleanXWIN.App.ViewModels;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using Xunit;

/// <summary>View-model tests. They never open a window and never touch real cleanup locations.</summary>
public sealed class ViewModelTests
{
    private sealed class ImmediateDispatcher : IUiDispatcher
    {
        public bool IsOnUiThread => true;

        public void Post(Action action) => action();
    }

    private sealed class SilentDialogs : IDialogService
    {
        public bool ConfirmResult { get; set; } = true;

        public List<string> Messages { get; } = new();

        public bool Confirm(string title, string message, string confirmLabel = "Continue", bool destructive = false)
        {
            Messages.Add(title + ": " + message);
            return ConfirmResult;
        }

        public void ShowInfo(string title, string message) => Messages.Add(title);

        public void ShowError(string title, string message) => Messages.Add("ERROR " + title);

        public string? PromptForText(string title, string label, string? initialValue = null) => initialValue;
    }

    private sealed class NoFolderPicker : IFolderPicker
    {
        public string? Pick(string title, string? initialDirectory = null) => null;
    }

    private sealed class MemorySettings : ISettingsService
    {
        public AppSettings Current { get; private set; } = new();

        public event EventHandler<AppSettings>? SettingsChanged;

        public Task LoadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            Current = settings;
            SettingsChanged?.Invoke(this, settings);
            return Task.CompletedTask;
        }
    }

    private sealed class MemoryAppData : IAppDataStore
    {
        public AppSettings? Settings { get; set; }

        public Task<AppSettings?> LoadSettingsAsync(CancellationToken cancellationToken = default) => Task.FromResult(Settings);

        public Task SaveSettingsAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            Settings = settings;
            return Task.CompletedTask;
        }

        public Task SaveReportAsync(ReportRecord record, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<IReadOnlyList<ReportRecord>> GetReportsAsync(int count, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ReportRecord>>(Array.Empty<ReportRecord>());

        public Task<IReadOnlyList<AuditEntry>> GetAuditLogAsync(int count, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>(Array.Empty<AuditEntry>());

        public Task<string> CreateBackupAsync(string destinationDirectory, CancellationToken cancellationToken = default) =>
            Task.FromResult(destinationDirectory);

        public Task<bool> CheckIntegrityAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<int> GetSchemaVersionAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
    }

    private sealed class StubDashboard : IDashboardService
    {
        public DashboardSnapshot Snapshot { get; set; } = new()
        {
            HealthScore = 88,
            HealthSummary = "Healthy",
            LastScanUtc = DateTime.UtcNow.AddDays(-1),
            System = new SystemSnapshot
            {
                OperatingSystem = "Windows 11",
                Edition = "Windows 11 Pro",
                MachineName = "TEST",
                CpuName = "Test CPU",
                CpuCores = 8,
                CpuLogicalProcessors = 16,
                MemoryLoadPercent = 50,
                Disks = new List<DiskInfo>
                {
                    new() { Name = "C:\\", IsReady = true, TotalBytes = 500, FreeBytes = 100 },
                },
            },
        };

        public Task<DashboardSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default) => Task.FromResult(Snapshot);
    }

    private sealed class StubReportService : IReportService
    {
        public Task<ReportDocument> BuildCleanupReportAsync(string? sessionId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ReportDocument { Title = "Cleanup", Kind = "Cleanup", Summary = "ok" });

        public Task<ReportDocument> BuildScanReportAsync(string? sessionId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ReportDocument { Title = "Scan", Kind = "Scan", Summary = "ok" });

        public Task<ReportFile> ExportAsync(ReportDocument document, string format, string destinationDirectory, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ReportFile
            {
                FilePath = Path.Combine(destinationDirectory, "report." + format),
                Format = format,
                SizeBytes = 128,
            });

        public Task<IReadOnlyList<ReportRecord>> GetHistoryAsync(int count, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ReportRecord>>(Array.Empty<ReportRecord>());
    }

    private sealed class StubPage : PageViewModelBase
    {
        private readonly string _key;

        public StubPage(string key, string title)
        {
            _key = key;
            _title = title;
        }

        private readonly string _title;

        public override string Key => _key;

        public override string Title => _title;

        public override string Subtitle => "subtitle";

        public override string Glyph => "\uE80F";

        public int LoadCount { get; private set; }

        public override Task LoadAsync(CancellationToken cancellationToken = default)
        {
            LoadCount++;
            return Task.CompletedTask;
        }
    }

    private static (ShellViewModel Shell, MemorySettings Settings, NavigationState Navigation, ToastService Toasts) CreateShell()
    {
        var settings = new MemorySettings();
        var navigation = new NavigationState();
        var dispatcher = new ImmediateDispatcher();
        var toasts = new ToastService(dispatcher, settings);

        var pages = new PageViewModelBase[]
        {
            new StubPage("dashboard", "Dashboard"),
            new StubPage("smart-scan", "Smart Scan"),
            new StubPage("reports", "Reports"),
        };

        var shell = new ShellViewModel(pages, settings, toasts, navigation, dispatcher);
        return (shell, settings, navigation, toasts);
    }

    [Fact]
    public void ShellExposesEveryPageAsNavigationItem()
    {
        var (shell, _, _, _) = CreateShell();
        Assert.Equal(3, shell.NavigationItems.Count);
        Assert.Equal("dashboard", shell.NavigationItems[0].Key);
    }

    [Fact]
    public async Task InitializeActivatesFirstPageAndRemembersIt()
    {
        var (shell, settings, _, _) = CreateShell();
        await shell.InitializeAsync();

        Assert.NotNull(shell.CurrentPage);
        Assert.Equal("Dashboard", shell.CurrentTitle);
        Assert.Equal("dashboard", settings.Current.LastSelectedPage);
    }

    [Fact]
    public async Task InitializeRestoresLastSelectedPage()
    {
        var (shell, settings, _, _) = CreateShell();
        settings.Current.LastSelectedPage = "reports";

        await shell.InitializeAsync();

        Assert.Equal("reports", shell.CurrentPage!.Key);
        Assert.Equal("Reports", shell.CurrentTitle);
    }

    [Fact]
    public async Task NavigationStateRequestsAreHonoured()
    {
        var (shell, _, navigation, _) = CreateShell();
        await shell.InitializeAsync();

        navigation.Request("smart-scan");
        Assert.Equal("smart-scan", shell.CurrentPage!.Key);
    }

    [Fact]
    public async Task LoadIsOnlyCalledForActivatedPages()
    {
        var (shell, _, _, _) = CreateShell();
        await shell.InitializeAsync();

        var dashboard = (StubPage)shell.NavigationItems[0].Page;
        var scan = (StubPage)shell.NavigationItems[1].Page;

        Assert.Equal(1, dashboard.LoadCount);
        Assert.Equal(0, scan.LoadCount);

        shell.NavigateTo("smart-scan");
        Assert.Equal(1, scan.LoadCount);
    }

    [Fact]
    public async Task ToastsAreSuppressedWhenNotificationsAreDisabled()
    {
        var (shell, settings, _, toasts) = CreateShell();
        settings.Current.ShowNotifications = false;
        await shell.InitializeAsync();

        var before = shell.Toasts.Count;
        toasts.Show("Title", "Message");
        Assert.Equal(before, shell.Toasts.Count);

        settings.Current.ShowNotifications = true;
        toasts.Show("Title", "Message");
        Assert.Equal(before + 1, shell.Toasts.Count);
    }

    [Fact]
    public async Task DashboardViewModelMapsSnapshot()
    {
        var dashboard = new DashboardViewModel(new StubDashboard(), new NavigationState());
        await dashboard.LoadAsync();

        Assert.Equal(88, dashboard.HealthScore);
        Assert.Contains("40", dashboard.DiskUsedPercent.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.False(dashboard.HasError);
        Assert.Equal("Windows 11 Pro", dashboard.OperatingSystem);
    }

    [Fact]
    public void DashboardQuickActionsRequestNavigation()
    {
        var navigation = new NavigationState();
        string? requested = null;
        navigation.NavigationRequested += (_, key) => requested = key;

        var dashboard = new DashboardViewModel(new StubDashboard(), navigation);
        dashboard.OpenSmartScanCommand.Execute(null);

        Assert.Equal("smart-scan", requested);
    }

    [Fact]
    public async Task SettingsViewModelSavesAndPersistsWhitelist()
    {
        var settings = new MemorySettings();
        var store = new MemoryAppData();
        var toasts = new ToastService(new ImmediateDispatcher(), settings);
        var viewModel = new SettingsViewModel(settings, store, new SilentDialogs(), toasts);

        await viewModel.LoadAsync();
        viewModel.QuarantineRetentionDays = 9;
        viewModel.WhitelistEntry = @"C:\Projects\Keep";
        viewModel.AddWhitelistCommand.Execute(null);
        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(9, settings.Current.QuarantineRetentionDays);
        Assert.Contains(@"C:\Projects\Keep", settings.Current.WhitelistedPaths);
        Assert.NotNull(store.Settings);
    }

    [Fact]
    public async Task SettingsViewModelRejectsEmptyWhitelistEntry()
    {
        var settings = new MemorySettings();
        var viewModel = new SettingsViewModel(settings, new MemoryAppData(), new SilentDialogs(),
            new ToastService(new ImmediateDispatcher(), settings));
        await viewModel.LoadAsync();

        viewModel.WhitelistEntry = "   ";
        viewModel.AddWhitelistCommand.Execute(null);

        Assert.Empty(viewModel.WhitelistedPaths);
    }

    [Fact]
    public async Task ReportsViewModelBuildsADocument()
    {
        var settings = new MemorySettings();
        var toasts = new ToastService(new ImmediateDispatcher(), settings);
        var viewModel = new ReportsViewModel(new StubReportService(), new SilentDialogs(), new NoFolderPicker(), toasts);

        await viewModel.LoadAsync();
        await viewModel.BuildCommand.ExecuteAsync(null);

        Assert.Equal("Cleanup", viewModel.DocumentTitle);
        Assert.Contains("Cleanup", viewModel.DocumentSummary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ReportsExportWithoutFolderSelectionDoesNothing()
    {
        var settings = new MemorySettings();
        var dialogs = new SilentDialogs();
        var toasts = new ToastService(new ImmediateDispatcher(), settings);
        var viewModel = new ReportsViewModel(new StubReportService(), dialogs, new NoFolderPicker(), toasts);

        await viewModel.LoadAsync();
        await viewModel.ExportCsvCommand.ExecuteAsync(null);

        Assert.Empty(viewModel.History);
    }

    [Fact]
    public async Task GuardedRunSurfacesErrorsWithoutThrowing()
    {
        var page = new FailingPage();
        await page.LoadAsync();

        Assert.True(page.HasError);
        Assert.Contains("boom", page.ErrorMessage, StringComparison.Ordinal);
        Assert.False(page.IsBusy);
    }

    private sealed class FailingPage : PageViewModelBase
    {
        public override string Key => "failing";

        public override string Title => "Failing";

        public override string Subtitle => "Failure handling";

        public override string Glyph => "\uE783";

        public override Task LoadAsync(CancellationToken cancellationToken = default) =>
            RunGuardedAsync(() => throw new InvalidOperationException("boom"), "Testing failure");
    }
}
