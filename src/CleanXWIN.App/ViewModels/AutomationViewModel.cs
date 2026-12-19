namespace CleanXWIN.App.ViewModels;

using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using CleanXWIN.App.Services;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using CleanXWIN.Modules.Automation;

/// <summary>
/// Automation: schedules registered with the Windows Task Scheduler. Jobs can scan, or clean only
/// the categories approved inside the job definition - never more.
/// </summary>
public sealed class AutomationViewModel : PageViewModelBase
{
    private readonly IScheduleService _schedules;
    private readonly AutomationJobRunner _runner;
    private readonly ICategoryCatalog _catalog;
    private readonly IDialogService _dialogs;
    private readonly ToastService _toasts;

    private ScheduledJob? _selectedJob;
    private string _jobName = "Weekly maintenance";
    private string _timeOfDay = "03:00";
    private bool _notify = true;
    private bool _cleanApproved;
    private string _history = "No automation history loaded.";
    private string _summary = "Create a job to run maintenance automatically.";

    public AutomationViewModel(
        IScheduleService schedules,
        AutomationJobRunner runner,
        ICategoryCatalog catalog,
        IDialogService dialogs,
        ToastService toasts)
    {
        _schedules = schedules ?? throw new ArgumentNullException(nameof(schedules));
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        _toasts = toasts ?? throw new ArgumentNullException(nameof(toasts));

        Jobs = new ObservableCollection<ScheduledJob>();
        ScheduleKinds = new ObservableCollection<string> { "Daily", "Weekly", "Monthly", "Custom interval (hours)" };
        CategoryChoices = new ObservableCollection<CategoryChoice>(
            _catalog.CreateCategories().Select(c => new CategoryChoice(c.Id, c.Title)));

        RefreshCommand = new AsyncRelayCommand(LoadAsync);
        SaveCommand = new AsyncRelayCommand(SaveAsync);
        NewCommand = new RelayCommand(ResetForm);
        PauseCommand = new AsyncRelayCommand(() => SetStateAsync(JobState.Paused));
        ResumeCommand = new AsyncRelayCommand(() => SetStateAsync(JobState.Active));
        DeleteCommand = new AsyncRelayCommand(DeleteAsync);
        RunNowCommand = new AsyncRelayCommand(RunNowAsync);
    }

    /// <inheritdoc />
    public override string Key => "automation";

    /// <inheritdoc />
    public override string Title => "Automation";

    /// <inheritdoc />
    public override string Subtitle => "Scheduled scans and approved cleanups through Task Scheduler";

    /// <inheritdoc />
    public override string Glyph => "\uE823";

    /// <summary>Existing jobs.</summary>
    public ObservableCollection<ScheduledJob> Jobs { get; }

    /// <summary>Available schedule kinds.</summary>
    public ObservableCollection<string> ScheduleKinds { get; }

    /// <summary>Categories that can be approved for automated cleanup.</summary>
    public ObservableCollection<CategoryChoice> CategoryChoices { get; }

    /// <summary>Selected job.</summary>
    public ScheduledJob? SelectedJob
    {
        get => _selectedJob;
        set
        {
            if (SetProperty(ref _selectedJob, value) && value is not null)
            {
                LoadForm(value);
            }
        }
    }

    /// <summary>Job name.</summary>
    public string JobName
    {
        get => _jobName;
        set => SetProperty(ref _jobName, value);
    }

    /// <summary>Time of day in HH:mm.</summary>
    public string TimeOfDay
    {
        get => _timeOfDay;
        set => SetProperty(ref _timeOfDay, value);
    }

    /// <summary>Selected schedule kind index.</summary>
    public int ScheduleKindIndex { get; set; }

    /// <summary>Day of week (0 = Sunday).</summary>
    public int DayOfWeek { get; set; } = 1;

    /// <summary>Day of month (1-28).</summary>
    public int DayOfMonth { get; set; } = 1;

    /// <summary>Custom interval in hours.</summary>
    public int CustomIntervalHours { get; set; } = 6;

    /// <summary>Show a notification when the job completes.</summary>
    public bool NotifyOnCompletion
    {
        get => _notify;
        set => SetProperty(ref _notify, value);
    }

    /// <summary>True when the job may clean approved categories.</summary>
    public bool CleanApprovedCategories
    {
        get => _cleanApproved;
        set => SetProperty(ref _cleanApproved, value);
    }

    /// <summary>History text.</summary>
    public string History
    {
        get => _history;
        private set => SetProperty(ref _history, value);
    }

    /// <summary>Summary text.</summary>
    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    /// <summary>Reloads jobs.</summary>
    public IAsyncRelayCommand RefreshCommand { get; }

    /// <summary>Saves the form as a job.</summary>
    public IAsyncRelayCommand SaveCommand { get; }

    /// <summary>Resets the form for a new job.</summary>
    public IRelayCommand NewCommand { get; }

    /// <summary>Pauses the selected job.</summary>
    public IAsyncRelayCommand PauseCommand { get; }

    /// <summary>Resumes the selected job.</summary>
    public IAsyncRelayCommand ResumeCommand { get; }

    /// <summary>Deletes the selected job.</summary>
    public IAsyncRelayCommand DeleteCommand { get; }

    /// <summary>Runs the selected job immediately.</summary>
    public IAsyncRelayCommand RunNowCommand { get; }

    /// <inheritdoc />
    public override async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        await RunGuardedAsync(async () =>
        {
            var jobs = await _schedules.GetJobsAsync(cancellationToken).ConfigureAwait(true);
            Jobs.Clear();
            foreach (var job in jobs)
            {
                Jobs.Add(job);
            }

            History = await _schedules.GetHistoryAsync(cancellationToken).ConfigureAwait(true);
            Summary = jobs.Count == 0
                ? "No automation job yet. Create one to run scans on a schedule."
                : $"{jobs.Count} job(s): {jobs.Count(j => j.State == JobState.Active)} active, {jobs.Count(j => j.State == JobState.Paused)} paused.";
        }).ConfigureAwait(true);
    }

    private void ResetForm()
    {
        SelectedJob = null;
        JobName = "Weekly maintenance";
        TimeOfDay = "03:00";
        ScheduleKindIndex = 1;
        NotifyOnCompletion = true;
        CleanApprovedCategories = false;
        foreach (var choice in CategoryChoices)
        {
            choice.IsApproved = false;
        }
    }

    private void LoadForm(ScheduledJob job)
    {
        JobName = job.Name;
        TimeOfDay = job.TimeOfDay;
        ScheduleKindIndex = (int)job.Kind;
        DayOfWeek = job.DayOfWeek;
        DayOfMonth = job.DayOfMonth;
        CustomIntervalHours = int.TryParse(job.CustomCron, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours) ? hours : 6;
        NotifyOnCompletion = job.NotifyOnCompletion;
        CleanApprovedCategories = job.Action == JobAction.ApprovedCleanup;

        foreach (var choice in CategoryChoices)
        {
            choice.IsApproved = job.ApprovedCategoryIds.Contains(choice.Id, StringComparer.OrdinalIgnoreCase);
        }
    }

    private async Task SaveAsync()
    {
        var job = SelectedJob ?? new ScheduledJob();
        job.Name = string.IsNullOrWhiteSpace(JobName) ? "Maintenance job" : JobName.Trim();
        job.Kind = (ScheduleKind)Math.Clamp(ScheduleKindIndex, 0, 3);
        job.TimeOfDay = TimeOfDay;
        job.DayOfWeek = DayOfWeek;
        job.DayOfMonth = DayOfMonth;
        job.CustomCron = CustomIntervalHours.ToString(CultureInfo.InvariantCulture);
        job.NotifyOnCompletion = NotifyOnCompletion;
        job.Action = CleanApprovedCategories ? JobAction.ApprovedCleanup : JobAction.ScanOnly;
        job.ApprovedCategoryIds = CategoryChoices.Where(c => c.IsApproved).Select(c => c.Id).ToList();
        job.State = JobState.Active;

        var problems = AutomationJobRunner.Validate(job);
        if (problems.Count > 0)
        {
            Summary = string.Join(" ", problems);
            _dialogs.ShowError("Job cannot be saved", string.Join("\n", problems));
            return;
        }

        await RunGuardedAsync(async () =>
        {
            var saved = await _schedules.SaveJobAsync(job).ConfigureAwait(true);
            Summary = $"Job '{saved.Name}' is active. Task Scheduler entry: {saved.WindowsTaskName}.";
            _toasts.Show("Automation", "Job saved and registered with Windows Task Scheduler.");
            await LoadAsync(CancellationToken.None).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    private async Task SetStateAsync(JobState state)
    {
        if (SelectedJob is null)
        {
            Summary = "Select a job first.";
            return;
        }

        await RunGuardedAsync(async () =>
        {
            var ok = await _schedules.SetJobStateAsync(SelectedJob.Id, state).ConfigureAwait(true);
            Summary = ok ? $"Job state changed to {state}." : "The job state could not be changed.";
            await LoadAsync(CancellationToken.None).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    private async Task DeleteAsync()
    {
        if (SelectedJob is null)
        {
            Summary = "Select a job first.";
            return;
        }

        var confirmed = _dialogs.Confirm(
            "Delete job?",
            $"The job '{SelectedJob.Name}' and its Windows Task Scheduler entry will be removed. History stays in the database.",
            "Delete job",
            destructive: true);

        if (!confirmed)
        {
            return;
        }

        await RunGuardedAsync(async () =>
        {
            var ok = await _schedules.DeleteJobAsync(SelectedJob.Id).ConfigureAwait(true);
            Summary = ok ? "Job deleted." : "The job could not be deleted.";
            ResetForm();
            await LoadAsync(CancellationToken.None).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    private async Task RunNowAsync()
    {
        if (SelectedJob is null)
        {
            Summary = "Select a job first.";
            return;
        }

        await RunGuardedAsync(async () =>
        {
            var outcome = await _runner.RunAsync(SelectedJob.Id).ConfigureAwait(true);
            var report = outcome.Report;
            History = report;
            Summary = "Job executed. See the history panel for details.";
            await LoadAsync(CancellationToken.None).ConfigureAwait(true);
        }).ConfigureAwait(true);
    }
}

/// <summary>Category checkbox used by the automation form.</summary>
public sealed class CategoryChoice
{
    public CategoryChoice(string id, string title)
    {
        Id = id;
        Title = title;
    }

    public string Id { get; }

    public string Title { get; }

    public bool IsApproved { get; set; }
}
