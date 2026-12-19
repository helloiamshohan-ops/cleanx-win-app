namespace CleanXWIN.App.ViewModels;

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using CleanXWIN.App.Services;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using CleanXWIN.Modules.SystemTools;

/// <summary>
/// System Tools: read-only viewers plus privileged tools that show their exact command line and ask
/// for confirmation before anything is launched.
/// </summary>
public sealed class SystemToolsViewModel : PageViewModelBase
{
    private readonly ISystemToolService _tools;
    private readonly DiagnosticBundleService _bundle;
    private readonly IDialogService _dialogs;
    private readonly IFolderPicker _folderPicker;
    private readonly ToastService _toasts;
    private string _output = "Choose a tool to run. Privileged tools show their command line first.";
    private DiagnosticItem? _selectedTool;

    public SystemToolsViewModel(
        ISystemToolService tools,
        DiagnosticBundleService bundle,
        IDialogService dialogs,
        IFolderPicker folderPicker,
        ToastService toasts)
    {
        _tools = tools ?? throw new ArgumentNullException(nameof(tools));
        _bundle = bundle ?? throw new ArgumentNullException(nameof(bundle));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _folderPicker = folderPicker ?? throw new ArgumentNullException(nameof(folderPicker));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));

        ToolItems = new ObservableCollection<ToolLink>();
        foreach (var tool in _tools.GetTools())
        {
            ToolItems.Add(new ToolLink(tool));
        }

        Services = new ObservableCollection<ServiceInfo>();
        Tasks = new ObservableCollection<ScheduledTaskInfo>();
        Events = new ObservableCollection<EventLogRecordDto>();
        Drivers = new ObservableCollection<DiagnosticItem>();
        Adapters = new ObservableCollection<DiagnosticItem>();

        RunToolCommand = new AsyncRelayCommand<object?>(RunToolAsync);
        LoadServicesCommand = new AsyncRelayCommand(LoadServicesAsync);
        LoadTasksCommand = new AsyncRelayCommand(LoadTasksAsync);
        LoadEventsCommand = new AsyncRelayCommand(LoadEventsAsync);
        LoadDriversCommand = new AsyncRelayCommand(LoadDriversAsync);
        LoadAdaptersCommand = new AsyncRelayCommand(LoadAdaptersAsync);
        SaveBundleCommand = new AsyncRelayCommand(SaveBundleAsync);
    }

    /// <inheritdoc />
    public override string Key => "system-tools";

    /// <inheritdoc />
    public override string Title => "System Tools";

    /// <inheritdoc />
    public override string Subtitle => "Diagnostics, services, tasks and event log - every command is shown";

    /// <inheritdoc />
    public override string Glyph => "\uE90F";

    /// <summary>Available tools.</summary>
    public ObservableCollection<ToolLink> ToolItems { get; }

    /// <summary>Windows services.</summary>
    public ObservableCollection<ServiceInfo> Services { get; }

    /// <summary>Scheduled tasks.</summary>
    public ObservableCollection<ScheduledTaskInfo> Tasks { get; }

    /// <summary>Recent error and warning events.</summary>
    public ObservableCollection<EventLogRecordDto> Events { get; }

    /// <summary>Signed drivers.</summary>
    public ObservableCollection<DiagnosticItem> Drivers { get; }

    /// <summary>Network adapters.</summary>
    public ObservableCollection<DiagnosticItem> Adapters { get; }

    /// <summary>Selected tool link.</summary>
    public DiagnosticItem? SelectedTool
    {
        get => _selectedTool;
        set => SetProperty(ref _selectedTool, value);
    }

    /// <summary>Output of the last tool run.</summary>
    public string Output
    {
        get => _output;
        private set => SetProperty(ref _output, value);
    }

    /// <summary>Runs a tool. The parameter is a tool id.</summary>
    public IAsyncRelayCommand<object?> RunToolCommand { get; }

    /// <summary>Loads the service list.</summary>
    public IAsyncRelayCommand LoadServicesCommand { get; }

    /// <summary>Loads the scheduled task list.</summary>
    public IAsyncRelayCommand LoadTasksCommand { get; }

    /// <summary>Loads recent event log entries.</summary>
    public IAsyncRelayCommand LoadEventsCommand { get; }

    /// <summary>Loads driver information.</summary>
    public IAsyncRelayCommand LoadDriversCommand { get; }

    /// <summary>Loads network adapter information.</summary>
    public IAsyncRelayCommand LoadAdaptersCommand { get; }

    /// <summary>Saves a diagnostic bundle.</summary>
    public IAsyncRelayCommand SaveBundleCommand { get; }

    private async Task RunToolAsync(object? parameter)
    {
        var toolId = parameter as string ?? (parameter as ToolLink)?.Definition.Id;
        if (string.IsNullOrWhiteSpace(toolId))
        {
            return;
        }

        var tool = _tools.GetTools().FirstOrDefault(t => t.Id == toolId);
        if (tool is null)
        {
            return;
        }

        if (tool.RequiresElevation)
        {
            var confirmed = _dialogs.Confirm(
                tool.Title,
                $"{tool.Description}\n\nExact command:\n{tool.CommandLine}\n\nImpact: {tool.ExpectedImpact}\n\n"
                + "This command needs administrator rights. Windows will show a UAC prompt; CleanX WIN never bypasses it.",
                "Run with elevation");
            if (!confirmed)
            {
                Output = "Cancelled before launch.";
                return;
            }
        }

        await RunGuardedAsync(async () =>
        {
            Output = "Running " + tool.CommandLine + "...";
            var result = await _tools.RunAsync(toolId, tool.RequiresElevation).ConfigureAwait(true);

            Output = $"Command: {result.FileName} {result.Arguments}\nExit code: {result.ExitCode}"
                + (result.TimedOut ? " (timed out)" : string.Empty)
                + "\n\n" + result.CombinedOutput;

            if (result.WasElevationRejected)
            {
                _toasts.Show("Elevation cancelled", result.StandardError, FindingSeverity.Medium);
            }
        }).ConfigureAwait(true);
    }

    private async Task LoadServicesAsync() =>
        await RunGuardedAsync(async () =>
        {
            var services = await _tools.GetServicesAsync().ConfigureAwait(true);
            Services.Clear();
            foreach (var service in services)
            {
                Services.Add(service);
            }

            Status = $"{services.Count:N0} service(s) listed.";
        }).ConfigureAwait(true);

    private async Task LoadTasksAsync() =>
        await RunGuardedAsync(async () =>
        {
            var tasks = await _tools.GetScheduledTasksAsync().ConfigureAwait(true);
            Tasks.Clear();
            foreach (var task in tasks)
            {
                Tasks.Add(task);
            }

            Status = $"{tasks.Count:N0} scheduled task(s) listed.";
        }).ConfigureAwait(true);

    private async Task LoadEventsAsync() =>
        await RunGuardedAsync(async () =>
        {
            var events = await _tools.GetRecentEventLogAsync(120).ConfigureAwait(true);
            Events.Clear();
            foreach (var record in events)
            {
                Events.Add(record);
            }

            Status = $"{events.Count:N0} recent error/warning event(s) listed.";
        }).ConfigureAwait(true);

    private async Task LoadDriversAsync() =>
        await RunGuardedAsync(async () =>
        {
            var drivers = await _tools.GetDriversAsync().ConfigureAwait(true);
            Drivers.Clear();
            foreach (var driver in drivers)
            {
                Drivers.Add(driver);
            }

            Status = $"{drivers.Count:N0} driver(s) listed.";
        }).ConfigureAwait(true);

    private async Task LoadAdaptersAsync() =>
        await RunGuardedAsync(async () =>
        {
            var adapters = await _tools.GetNetworkAdaptersAsync().ConfigureAwait(true);
            Adapters.Clear();
            foreach (var adapter in adapters)
            {
                Adapters.Add(adapter);
            }

            Status = $"{adapters.Count:N0} adapter(s) listed.";
        }).ConfigureAwait(true);

    private async Task SaveBundleAsync()
    {
        var folder = _folderPicker.Pick("Where should the diagnostic bundle be saved?");
        if (string.IsNullOrWhiteSpace(folder))
        {
            return;
        }

        await RunGuardedAsync(async () =>
        {
            var text = await _bundle.BuildAsync().ConfigureAwait(true);
            var path = Path.Combine(folder, $"cleanxwin-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            await File.WriteAllTextAsync(path, text).ConfigureAwait(true);
            Output = "Diagnostic bundle written to:\n" + path + "\n\n" + text;
        }).ConfigureAwait(true);
    }
}

/// <summary>Link between a tool definition and its command.</summary>
public sealed class ToolLink
{
    public ToolLink(SystemToolDefinition definition)
    {
        Definition = definition;
    }

    public SystemToolDefinition Definition { get; }

    public string Title => Definition.Title;

    public string Description => Definition.Description;

    public string CommandLine => Definition.CommandLine;

    public bool RequiresElevation => Definition.RequiresElevation;

    public string ElevationBadge => Definition.RequiresElevation ? "Administrator" : "Standard user";
}
