namespace CleanXWIN.App;

using System.IO;
using CleanXWIN.App.Services;
using CleanXWIN.App.ViewModels;
using CleanXWIN.Core.Audit;
using CleanXWIN.Core.Paths;
using CleanXWIN.Core.Recovery;
using CleanXWIN.Core.Reporting;
using CleanXWIN.Core.Rules;
using CleanXWIN.Core.Safety;
using CleanXWIN.Core.Scanning;
using CleanXWIN.Core.Settings;
using CleanXWIN.Data;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Engine;
using CleanXWIN.Modules.Automation;
using CleanXWIN.Modules.DeepCleaner;
using CleanXWIN.Modules.DiskAnalyzer;
using CleanXWIN.Modules.Optimizer;
using CleanXWIN.Modules.Privacy;
using CleanXWIN.Modules.Recovery;
using CleanXWIN.Modules.Registry;
using CleanXWIN.Modules.SmartCleaner;
using CleanXWIN.Modules.Startup;
using CleanXWIN.Modules.SystemTools;
using CleanXWIN.Modules.Uninstaller;
using CleanXWIN.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;

/// <summary>
/// Single composition root. Every dependency is explicit; there is no service locator in the page
/// view models and no hidden global state beyond the documented singletons below.
/// </summary>
public static class CompositionRoot
{
    /// <summary>Builds the application service provider.</summary>
    public static ServiceProvider Build()
    {
        var services = new ServiceCollection();

        // ---------- Platform and cross-cutting ----------
        services.AddSingleton<IPlatformInfo, WindowsPlatformInfo>();
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IFileSystem, PhysicalFileSystem>();
        services.AddSingleton(provider =>
        {
            var platform = provider.GetRequiredService<IPlatformInfo>();
            return new SqliteDatabase(Path.Combine(platform.AppDataDirectory, "cleanxwin.db"));
        });

        // ---------- Persistence ----------
        services.AddSingleton<SqliteAppDataStore>();
        services.AddSingleton<IAppDataStore>(sp => sp.GetRequiredService<SqliteAppDataStore>());
        services.AddSingleton<SqliteHistoryStore>();
        services.AddSingleton<IScanHistoryStore>(sp => sp.GetRequiredService<SqliteHistoryStore>());
        services.AddSingleton<ICleanupHistoryStore>(sp => sp.GetRequiredService<SqliteHistoryStore>());
        services.AddSingleton<SqliteQuarantineStore>();
        services.AddSingleton<IQuarantineStore>(sp => sp.GetRequiredService<SqliteQuarantineStore>());
        services.AddSingleton<IAuditStore>(sp => sp.GetRequiredService<SqliteQuarantineStore>());
        services.AddSingleton<IJobStore, SqliteJobStore>();

        // ---------- Audit and settings ----------
        services.AddSingleton<IAuditLogger, AuditLogger>();
        services.AddSingleton<ISettingsService, SettingsService>();

        // ---------- Safety and engine ----------
        services.AddSingleton<IPathSafetyValidator, DefaultPathSafetyValidator>();
        services.AddSingleton<TemplateExpander>();
        services.AddSingleton<Sha256Hasher>();
        services.AddSingleton<CleanerRuleCatalog>();
        services.AddSingleton<ICleanupRuleProvider>(sp => sp.GetRequiredService<CleanerRuleCatalog>());
        services.AddSingleton<ICategoryCatalog>(sp => sp.GetRequiredService<CleanerRuleCatalog>());
        services.AddSingleton<IScanner, SmartScanner>();
        services.AddSingleton<ICleanupExecutor, CleanupExecutor>();
        services.AddSingleton<IQuarantineService, QuarantineService>();
        services.AddSingleton<IRecoveryService, RecoveryService>();
        services.AddSingleton<IReportService, ReportService>();
        services.AddSingleton<IDashboardService, DashboardService>();

        // ---------- Windows integration ----------
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddSingleton<IRegistryAccessor, RegistryAccessor>();
        services.AddSingleton<IRegistryBackupService, RegistryBackupService>();
        services.AddSingleton<StartupBackupStore>();
        services.AddSingleton<IRecycleBinService, RecycleBinService>();
        services.AddSingleton<IClipboardService, ClipboardService>();
        services.AddSingleton<ISystemInfoService, WindowsSystemInfoService>();
        services.AddSingleton<IApplicationInventoryService, ApplicationInventoryService>();
        services.AddSingleton<IStartupInventoryService, StartupInventoryService>();
        services.AddSingleton<IScheduleService, WindowsSchedulerService>();
        services.AddSingleton<ISystemToolService, SystemToolService>();
        services.AddSingleton<ISystemOptimizerService, SystemOptimizerService>();

        // ---------- Modules ----------
        services.AddSingleton<SmartCleanService>();
        services.AddSingleton<IDeepCleanService, DeepCleanService>();
        services.AddSingleton<IRegistryMaintenanceService, RegistryMaintenanceService>();
        services.AddSingleton<IPrivacyService, PrivacyService>();
        services.AddSingleton<IUninstallService, UninstallService>();
        services.AddSingleton<StartupAnalysisService>();
        services.AddSingleton<IDiskAnalysisService, DiskAnalysisService>();
        services.AddSingleton<OptimizerRecommendationService>();
        services.AddSingleton<DiagnosticBundleService>();
        services.AddSingleton<AutomationJobRunner>();
        services.AddSingleton<RecoveryPlanner>();

        // ---------- UI services ----------
        services.AddSingleton<IUiDispatcher, WpfUiDispatcher>();
        services.AddSingleton<ToastService>();
        services.AddSingleton<IDialogService, DialogService>();
        services.AddSingleton<IFolderPicker, FolderPicker>();
        services.AddSingleton<NavigationState>();
        services.AddSingleton<ScanSessionState>();

        // ---------- View models ----------
        services.AddSingleton<ShellViewModel>();
        AddPage<DashboardViewModel>(services);
        AddPage<SmartScanViewModel>(services);
        AddPage<SmartCleanerViewModel>(services);
        AddPage<DeepCleanerViewModel>(services);
        AddPage<RegistryViewModel>(services);
        AddPage<PrivacyViewModel>(services);
        AddPage<UninstallerViewModel>(services);
        AddPage<StartupViewModel>(services);
        AddPage<DiskAnalyzerViewModel>(services);
        AddPage<OptimizerViewModel>(services);
        AddPage<SystemToolsViewModel>(services);
        AddPage<AutomationViewModel>(services);
        AddPage<RecoveryViewModel>(services);
        AddPage<ReportsViewModel>(services);
        AddPage<SettingsViewModel>(services);
        AddPage<AboutViewModel>(services);

        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = false,
            ValidateScopes = false,
        });
    }

    /// <summary>Configures Serilog for local, opt-in diagnostics logging.</summary>
    public static Serilog.ILogger ConfigureLogging(string appDataDirectory, bool enabled)
    {
        var configuration = new LoggerConfiguration().MinimumLevel.Information();

        if (enabled)
        {
            var logDirectory = Path.Combine(appDataDirectory, "logs");
            Directory.CreateDirectory(logDirectory);
            configuration = configuration.WriteTo.File(
                Path.Combine(logDirectory, "cleanxwin-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7,
                shared: true);
        }

        return configuration.CreateLogger();
    }

    /// <summary>Adds logging to a service collection for the given Serilog logger.</summary>
    public static IServiceCollection AddAppLogging(this IServiceCollection services, Serilog.ILogger logger)
    {
        services.AddLogging(builder => builder.ClearProviders().AddSerilog(logger, dispose: false));
        return services;
    }

    private static void AddPage<TViewModel>(IServiceCollection services)
        where TViewModel : PageViewModelBase
    {
        services.AddSingleton<TViewModel>();
        services.AddSingleton<PageViewModelBase>(sp => sp.GetRequiredService<TViewModel>());
    }
}
