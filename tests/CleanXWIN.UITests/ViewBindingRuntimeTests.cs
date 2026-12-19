namespace CleanXWIN.UITests;

using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using CleanXWIN.App.Converters;
using CleanXWIN.App.Services;
using CleanXWIN.App.ViewModels;
using CleanXWIN.App.Views;
using CleanXWIN.Core.Rules;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using CleanXWIN.Modules.SmartCleaner;
using Xunit;

/// <summary>
/// Runtime binding checks for the start-up crash reported in issue #4.
/// <para>
/// WPF binds <see cref="RangeBase.ValueProperty"/> two-way by default. When such a binding points
/// at a read-only view-model property, WPF throws <see cref="InvalidOperationException"/> while
/// the view is being loaded ("A TwoWay or OneWayToSource binding cannot work on the read-only
/// property …"), which used to take the whole application down on start-up.
/// </para>
/// <para>
/// These tests build the real views with real view models on an STA thread, attach the data
/// context (which activates every binding) and then assert that each progress bar carries an
/// explicit one-way binding. They need WPF but no interactive desktop.
/// </para>
/// </summary>
public sealed class ViewBindingRuntimeTests
{
    [Fact]
    public void DashboardViewAcceptsReadOnlyProgressProperties()
    {
        WpfTestHost.Run(() =>
        {
            var viewModel = new DashboardViewModel(new StubDashboardService(), new NavigationState());
            var view = new DashboardView();

            // This is where the issue #4 crash happened: attaching the data context activates the
            // ProgressBar.Value bindings and throws when they try to bind two-way.
            view.DataContext = viewModel;
            Realize(view);

            var progressBars = FindDescendants<ProgressBar>(view).ToList();
            Assert.Equal(3, progressBars.Count);

            var paths = new List<string>();
            foreach (var progressBar in progressBars)
            {
                var binding = BindingOperations.GetBinding(progressBar, RangeBase.ValueProperty);
                Assert.NotNull(binding);
                Assert.Equal(BindingMode.OneWay, binding!.Mode);
                paths.Add(binding.Path?.Path ?? string.Empty);
            }

            Assert.Equal(
                new[] { "DiskUsedPercent", "HealthScore", "MemoryLoadPercent" },
                paths.OrderBy(path => path, StringComparer.Ordinal).ToArray());
        });
    }

    [Fact]
    public void SmartCleanerViewAcceptsReadOnlyProgressProperty()
    {
        WpfTestHost.Run(() =>
        {
            var settings = new FakeSettingsService();
            var toasts = new ToastService(new InlineDispatcher(), settings);
            var smartClean = new SmartCleanService(
                Stub.For<IScanner>(),
                Stub.For<ICleanupExecutor>(),
                Stub.For<IRecycleBinService>(),
                Stub.For<IScanHistoryStore>(),
                Stub.For<ICleanupHistoryStore>(),
                Stub.For<IAuditLogger>(),
                Stub.For<IClock>());

            var viewModel = new SmartCleanerViewModel(
                smartClean,
                new CleanerRuleCatalog(),
                settings,
                new ScanSessionState(),
                Stub.For<IDialogService>(),
                toasts);

            var view = new SmartCleanerView();
            view.DataContext = viewModel;
            Realize(view);

            var progressBars = FindDescendants<ProgressBar>(view).ToList();
            Assert.Single(progressBars);

            var binding = BindingOperations.GetBinding(progressBars[0], RangeBase.ValueProperty);
            Assert.NotNull(binding);
            Assert.Equal(BindingMode.OneWay, binding!.Mode);
            Assert.Equal("Progress", binding.Path?.Path);
        });
    }

    /// <summary>
    /// The page container instantiates a view for every page without showing it; this reproduces
    /// that step (load the markup, attach a view model, lay the view out) for the pages that
    /// carry progress bars.
    /// </summary>
    private static void Realize(FrameworkElement view)
    {
        view.Measure(new Size(1280, 900));
        view.Arrange(new Rect(0, 0, 1280, 900));
        view.UpdateLayout();

        // Force any pending data-binding transfer so a deferred exception cannot escape the test.
        view.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
        view.UpdateLayout();
    }

    private static IEnumerable<T> FindDescendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        var visited = new HashSet<DependencyObject> { root };
        var pending = new Stack<DependencyObject>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            var current = pending.Pop();
            foreach (var child in EnumerateChildren(current))
            {
                if (!visited.Add(child))
                {
                    continue;
                }

                if (child is T match)
                {
                    yield return match;
                }

                pending.Push(child);
            }
        }
    }

    private static IEnumerable<DependencyObject> EnumerateChildren(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
        }

        if (root is Visual)
        {
            var visualCount = VisualTreeHelper.GetChildrenCount(root);
            for (var index = 0; index < visualCount; index++)
            {
                yield return VisualTreeHelper.GetChild(root, index);
            }
        }
    }

    private sealed class StubDashboardService : IDashboardService
    {
        public Task<DashboardSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new DashboardSnapshot());
    }

    private sealed class FakeSettingsService : ISettingsService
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

    private sealed class InlineDispatcher : IUiDispatcher
    {
        public bool IsOnUiThread => true;

        public void Post(Action action) => action();
    }
}

/// <summary>Interface stubs for view-model construction; no method is expected to be called.</summary>
internal static class Stub
{
    public static T For<T>()
        where T : class => DispatchProxy.Create<T, InterfaceStub>();
}

internal class InterfaceStub : DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var returnType = targetMethod?.ReturnType ?? typeof(void);

        if (returnType == typeof(void))
        {
            return null;
        }

        if (returnType == typeof(Task))
        {
            return Task.CompletedTask;
        }

        if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>))
        {
            var resultType = returnType.GetGenericArguments()[0];
            var result = DefaultValue(resultType);
            return typeof(Task)
                .GetMethod(nameof(Task.FromResult))!
                .MakeGenericMethod(resultType)
                .Invoke(null, new[] { result });
        }

        return DefaultValue(returnType);
    }

    private static object? DefaultValue(Type type)
    {
        if (type == typeof(string))
        {
            return string.Empty;
        }

        if (type.IsValueType)
        {
            return Activator.CreateInstance(type);
        }

        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            if (definition == typeof(IReadOnlyList<>) || definition == typeof(IList<>))
            {
                return Array.CreateInstance(type.GetGenericArguments()[0], 0);
            }
        }

        return null;
    }
}

/// <summary>
/// Hosts WPF on one dedicated STA thread with the application resources loaded, because WPF
/// allows only a single <see cref="Application"/> per process and everything it owns is bound to
/// that thread's dispatcher.
/// </summary>
internal static class WpfTestHost
{
    private static readonly Lazy<Dispatcher> HostDispatcher = new(StartHost, LazyThreadSafetyMode.ExecutionAndPublication);

    public static void Run(Action action)
    {
        Exception? failure = null;

        HostDispatcher.Value.Invoke(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private static Dispatcher StartHost()
    {
        Dispatcher? dispatcher = null;
        Exception? startupFailure = null;
        using var ready = new ManualResetEventSlim();

        var thread = new Thread(() =>
        {
            try
            {
                var application = new Application
                {
                    ShutdownMode = ShutdownMode.OnExplicitShutdown,
                };

                LoadResources(application);

                dispatcher = Dispatcher.CurrentDispatcher;
            }
            catch (Exception exception)
            {
                startupFailure = exception;
            }
            finally
            {
                ready.Set();
            }

            if (startupFailure is null)
            {
                Dispatcher.Run();
            }
        })
        {
            IsBackground = true,
            Name = "CleanXWIN WPF test host",
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();

        if (startupFailure is not null)
        {
            ExceptionDispatchInfo.Capture(startupFailure).Throw();
        }

        Assert.NotNull(dispatcher);
        return dispatcher!;
    }

    /// <summary>
    /// Mirrors the resources App.xaml registers (theme dictionaries plus converters). The
    /// dictionaries are addressed with pack URIs so they resolve against the application assembly
    /// even though the test host is the entry assembly.
    /// </summary>
    private static void LoadResources(Application application)
    {
        AddDictionary(application, "Theme/Colors.xaml");
        AddDictionary(application, "Theme/Styles.xaml");

        application.Resources["BoolToVisibility"] = new BooleanToVisibilityConverter();
        application.Resources["InverseBoolToVisibility"] = new InverseBoolToVisibilityConverter();
        application.Resources["BytesToText"] = new BytesToTextConverter();
        application.Resources["RelativeTime"] = new RelativeTimeConverter();
        application.Resources["SafetyLevelToBrush"] = new SafetyLevelToBrushConverter();
        application.Resources["SafetyLevelToText"] = new SafetyLevelToTextConverter();
        application.Resources["SeverityToBrush"] = new SeverityToBrushConverter();
        application.Resources["NullToVisibility"] = new NullToVisibilityConverter();
        application.Resources["EmptyStringToVisibility"] = new EmptyStringToVisibilityConverter();
        application.Resources["StatusToBrush"] = new StatusToBrushConverter();
        application.Resources["PercentToText"] = new PercentToTextConverter();
    }

    private static void AddDictionary(Application application, string relativePath)
    {
        var uri = new Uri($"pack://application:,,,/CleanXWIN;component/{relativePath}", UriKind.Absolute);
        application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = uri });
    }
}
