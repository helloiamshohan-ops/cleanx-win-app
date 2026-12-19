namespace CleanXWIN.UITests;

using System.Windows;
using System.Windows.Controls;
using CleanXWIN.App.Services;
using CleanXWIN.App.ViewModels;
using CleanXWIN.App.Views;
using CleanXWIN.Core.Rules;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using CleanXWIN.Modules.Automation;
using CleanXWIN.Modules.Optimizer;
using CleanXWIN.Modules.Recovery;
using CleanXWIN.Modules.SmartCleaner;
using CleanXWIN.Modules.Startup;
using CleanXWIN.Modules.SystemTools;
using Xunit;

/// <summary>
/// Navigation sweep: every page the shell can show is built the way the running application builds
/// it (data template → view → data context → layout), and the shell window is built on top of all
/// of them. This is the automated equivalent of clicking through the sidebar: a page that throws
/// while its view is constructed, or that renders nothing, fails here instead of during a release
/// smoke test.
/// </summary>
public sealed class NavigationSweepTests
{
    /// <summary>Every page view paired with a fully constructed view model.</summary>
    private static IEnumerable<(string ViewName, PageViewModelBase Page)> BuildPages(TestServices services)
    {
        var catalog = new CleanerRuleCatalog();

        yield return ("DashboardView", new DashboardViewModel(Stub.For<IDashboardService>(), services.Navigation));
        yield return ("SmartScanView", new SmartScanViewModel(
            services.SmartClean, catalog, services.Settings, services.Session, services.Navigation, services.Toasts));
        yield return ("SmartCleanerView", new SmartCleanerViewModel(
            services.SmartClean, catalog, services.Settings, services.Session, services.Dialogs, services.Toasts));
        yield return ("DeepCleanerView", new DeepCleanerViewModel(
            Stub.For<IDeepCleanService>(), services.FolderPicker, services.Toasts));
        yield return ("RegistryView", new RegistryViewModel(
            Stub.For<IRegistryMaintenanceService>(), services.Dialogs, services.Toasts));
        yield return ("PrivacyView", new PrivacyViewModel(
            Stub.For<IPrivacyService>(), services.Dialogs, services.Toasts));
        yield return ("UninstallerView", new UninstallerViewModel(
            Stub.For<IApplicationInventoryService>(), Stub.For<IUninstallService>(), services.Dialogs, services.Toasts));
        yield return ("StartupView", new StartupViewModel(
            new StartupAnalysisService(Stub.For<IStartupInventoryService>()),
            Stub.For<IStartupInventoryService>(),
            services.Dialogs,
            services.Toasts));
        yield return ("DiskAnalyzerView", new DiskAnalyzerViewModel(
            Stub.For<IDiskAnalysisService>(), Stub.For<ISystemInfoService>(), services.FolderPicker));
        yield return ("OptimizerView", new OptimizerViewModel(
            new OptimizerRecommendationService(Stub.For<ISystemOptimizerService>()),
            Stub.For<ISystemOptimizerService>(),
            services.Dialogs,
            services.Toasts));
        yield return ("SystemToolsView", new SystemToolsViewModel(
            Stub.For<ISystemToolService>(),
            new DiagnosticBundleService(Stub.For<ISystemInfoService>(), Stub.For<ISystemToolService>(), Stub.For<IClock>()),
            services.Dialogs,
            services.FolderPicker,
            services.Toasts));
        yield return ("AutomationView", new AutomationViewModel(
            Stub.For<IScheduleService>(),
            new AutomationJobRunner(
                Stub.For<IJobStore>(),
                Stub.For<IScanner>(),
                Stub.For<ICleanupExecutor>(),
                Stub.For<IScanHistoryStore>(),
                Stub.For<ICleanupHistoryStore>(),
                Stub.For<IAuditLogger>(),
                Stub.For<IClock>()),
            catalog,
            services.Dialogs,
            services.Toasts));
        yield return ("RecoveryView", new RecoveryViewModel(
            new RecoveryPlanner(Stub.For<IRecoveryService>(), services.Settings, Stub.For<IClock>()),
            services.Dialogs,
            services.Toasts));
        yield return ("ReportsView", new ReportsViewModel(
            Stub.For<IReportService>(), services.Dialogs, services.FolderPicker, services.Toasts));
        yield return ("SettingsView", new SettingsViewModel(
            services.Settings, Stub.For<IAppDataStore>(), services.Dialogs, services.Toasts));
        yield return ("AboutView", new AboutViewModel(
            Stub.For<ISystemInfoService>(), services.FolderPicker, services.Toasts));
    }

    [Fact]
    public void EveryPageRendersWithItsViewModel()
    {
        WpfTestHost.Run(() =>
        {
            var services = new TestServices();
            var failures = new List<string>();
            var constructed = 0;

            foreach (var (viewName, page) in BuildPages(services))
            {
                try
                {
                    Assert.False(string.IsNullOrWhiteSpace(page.Key), $"{viewName}: page key is empty.");
                    Assert.False(string.IsNullOrWhiteSpace(page.Title), $"{viewName}: page title is empty.");

                    var view = CreateView(viewName);
                    view.DataContext = page;
                    NavigationTestHost.Realize(view);

                    Assert.True(
                        NavigationTestHost.CountVisualDescendants(view) > 1,
                        $"{viewName}: the page rendered no content.");
                    constructed++;
                }
                catch (Exception exception)
                {
                    failures.Add($"{viewName}: {exception.GetType().Name}: {exception.Message}");
                }
            }

            Assert.Equal(16, constructed);
            Assert.True(failures.Count == 0, "Pages failed to render:" + Environment.NewLine + string.Join(Environment.NewLine, failures));
        });
    }

    [Fact]
    public void ShellWindowRendersWithEveryPage()
    {
        WpfTestHost.Run(() =>
        {
            var services = new TestServices();
            var pages = BuildPages(services).Select(pair => pair.Page).ToList();
            var shell = new ShellViewModel(pages, services.Settings, services.Toasts, services.Navigation, services.Dispatcher);

            var window = new MainWindow { DataContext = shell };
            try
            {
                Assert.Equal(16, shell.NavigationItems.Count);
                Assert.NotNull(shell.CurrentPage);
                Assert.Equal(pages[0].Key, shell.CurrentPage!.Key);

                // Navigating to every page must keep working after the window is loaded.
                foreach (var item in shell.NavigationItems)
                {
                    shell.NavigateTo(item.Key);
                    Assert.Same(item.Page, shell.CurrentPage);
                }

                NavigationTestHost.Realize(window);

                Assert.True(
                    NavigationTestHost.CountVisualDescendants(window) > 1,
                    "The shell window rendered no content.");
            }
            finally
            {
                window.Content = null;
            }
        });
    }

    private static UserControl CreateView(string viewName)
    {
        var type = typeof(DashboardView).Assembly.GetType("CleanXWIN.App.Views." + viewName);
        Assert.NotNull(type);
        return (UserControl)Activator.CreateInstance(type!)!;
    }
}

/// <summary>Shared doubles used by the navigation sweep.</summary>
internal sealed class TestServices
{
    public TestServices()
    {
        Settings = new FakeSettingsService();
        Dispatcher = new InlineDispatcher();
        Toasts = new ToastService(Dispatcher, Settings);
        Navigation = new NavigationState();
        Session = new ScanSessionState();
        Dialogs = Stub.For<IDialogService>();
        FolderPicker = Stub.For<IFolderPicker>();

        SmartClean = new SmartCleanService(
            Stub.For<IScanner>(),
            Stub.For<ICleanupExecutor>(),
            Stub.For<IRecycleBinService>(),
            Stub.For<IScanHistoryStore>(),
            Stub.For<ICleanupHistoryStore>(),
            Stub.For<IAuditLogger>(),
            Stub.For<IClock>());
    }

    public FakeSettingsService Settings { get; }

    public InlineDispatcher Dispatcher { get; }

    public ToastService Toasts { get; }

    public NavigationState Navigation { get; }

    public ScanSessionState Session { get; }

    public IDialogService Dialogs { get; }

    public IFolderPicker FolderPicker { get; }

    public SmartCleanService SmartClean { get; }
}

internal sealed class FakeSettingsService : ISettingsService
{
    public AppSettings Current { get; } = new();

    public event EventHandler<AppSettings>? SettingsChanged;

    public Task LoadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        SettingsChanged?.Invoke(this, settings);
        return Task.CompletedTask;
    }
}

internal sealed class InlineDispatcher : IUiDispatcher
{
    public bool IsOnUiThread => true;

    public void Post(Action action) => action();
}

/// <summary>Layout helpers shared by the view tests.</summary>
internal static class NavigationTestHost
{
    /// <summary>
    /// Lays the element out so its templates, styles and bindings are all realised. A
    /// <see cref="Window"/> needs a presentation source for that; when the test environment cannot
    /// provide one, its content is laid out directly instead.
    /// </summary>
    public static void Realize(FrameworkElement element)
    {
        try
        {
            Measure(element);
        }
        catch (InvalidOperationException) when (element is Window { Content: FrameworkElement content })
        {
            Measure(content);
        }
    }

    private static void Measure(FrameworkElement element)
    {
        element.Measure(new Size(1440, 960));
        element.Arrange(new Rect(0, 0, 1440, 960));
        element.UpdateLayout();
    }

    /// <summary>Counts every child in the logical and visual tree of the element.</summary>
    public static int CountVisualDescendants(DependencyObject root)
    {
        var visited = new HashSet<DependencyObject> { root };
        var pending = new Stack<DependencyObject>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            var current = pending.Pop();

            foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(current).OfType<DependencyObject>())
            {
                if (visited.Add(child))
                {
                    pending.Push(child);
                }
            }

            if (current is System.Windows.Media.Visual)
            {
                var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(current);
                for (var index = 0; index < count; index++)
                {
                    var child = System.Windows.Media.VisualTreeHelper.GetChild(current, index);
                    if (visited.Add(child))
                    {
                        pending.Push(child);
                    }
                }
            }
        }

        return visited.Count - 1;
    }
}
