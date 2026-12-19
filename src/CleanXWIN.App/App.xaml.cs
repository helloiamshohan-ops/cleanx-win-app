namespace CleanXWIN.App;

using System.Windows;
using System.Windows.Threading;
using CleanXWIN.App.Services;
using CleanXWIN.App.ViewModels;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Modules.Automation;
using Microsoft.Extensions.DependencyInjection;
using Serilog;

/// <summary>
/// Application entry point. A normal launch shows the shell; an <c>--automation-run</c> launch runs a
/// scheduled job head-less and exits with a status code the Task Scheduler can read.
/// </summary>
public partial class App : Application
{
    private ServiceProvider? _services;

    /// <inheritdoc />
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;

        try
        {
            var automationJobId = AutomationCli.TryGetJobId(e.Args);

            if (automationJobId is not null)
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var exitCode = RunAutomationAsync(automationJobId).GetAwaiter().GetResult();
                Shutdown(exitCode);
                return;
            }

            ShutdownMode = ShutdownMode.OnMainWindowClose;
            _services = CompositionRoot.Build();

            var platform = _services.GetRequiredService<IPlatformInfo>();
            var settings = _services.GetRequiredService<ISettingsService>();
            settings.LoadAsync().GetAwaiter().GetResult();

            Log.Logger = CompositionRoot.ConfigureLogging(platform.AppDataDirectory, settings.Current.EnableDiagnosticsLog);
            Log.Information("CleanX WIN starting on {Machine} build {Build}", platform.MachineName, platform.WindowsBuild);

            var shell = _services.GetRequiredService<ShellViewModel>();
            var window = new Views.MainWindow { DataContext = shell };

            MainWindow = window;
            window.Show();

            _ = shell.InitializeAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "CleanX WIN could not start.\n\n" + ex.Message + "\n\nSee the logs folder for details.",
                "CleanX WIN",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            Shutdown(1);
        }
    }

    /// <inheritdoc />
    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            Log.Information("CleanX WIN exiting with code {Code}", e.ApplicationExitCode);
            Log.CloseAndFlush();
        }
        catch (Exception)
        {
            // Logging shutdown must never throw.
        }

        _services?.Dispose();
        base.OnExit(e);
    }

    private async Task<int> RunAutomationAsync(string jobId)
    {
        try
        {
            _services = CompositionRoot.Build();
            var platform = _services.GetRequiredService<IPlatformInfo>();
            var settings = _services.GetRequiredService<ISettingsService>();
            await settings.LoadAsync().ConfigureAwait(false);

            var logDirectory = Path.Combine(platform.AppDataDirectory, "logs");
            Directory.CreateDirectory(logDirectory);
            var logFile = Path.Combine(logDirectory, $"automation-{DateTime.Now:yyyyMMdd-HHmmss}.log");

            var runner = _services.GetRequiredService<AutomationJobRunner>();
            using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(30));

            var result = await runner.RunAsync(jobId, cancellation.Token).ConfigureAwait(false);
            await File.WriteAllTextAsync(logFile, result.Report, CancellationToken.None).ConfigureAwait(false);

            return result.ExitCode;
        }
        catch (Exception ex)
        {
            try
            {
                var directory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "CleanXWIN",
                    "logs");
                Directory.CreateDirectory(directory);
                await File.WriteAllTextAsync(
                    Path.Combine(directory, $"automation-error-{DateTime.Now:yyyyMMdd-HHmmss}.log"),
                    ex.ToString(),
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Nothing else can be done head-less.
            }

            return 2;
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            Log.Error(e.Exception, "Unhandled dispatcher exception");
        }
        catch (Exception)
        {
            // Ignored.
        }

        MessageBox.Show(
            "An unexpected error occurred.\n\n" + e.Exception.Message,
            "CleanX WIN",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);

        e.Handled = true;
    }
}

/// <summary>Parses the head-less automation command line.</summary>
public static class AutomationCli
{
    /// <summary>Returns the job id when the process was started by the Task Scheduler.</summary>
    public static string? TryGetJobId(string[] args)
    {
        if (args is null || args.Length < 2)
        {
            return null;
        }

        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--automation-run", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(args[i + 1]))
            {
                return args[i + 1];
            }
        }

        return null;
    }
}
