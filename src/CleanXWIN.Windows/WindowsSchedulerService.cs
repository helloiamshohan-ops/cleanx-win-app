namespace CleanXWIN.Windows;

using System.Globalization;
using System.Runtime.Versioning;
using System.Text;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>
/// Automation jobs are executed by the Windows Task Scheduler through <c>schtasks.exe</c>, which is
/// the supported command-line interface. Tasks are created with limited privileges, point at the
/// installed application executable, and only ever carry the job id as an argument.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsSchedulerService : IScheduleService
{
    private const string TaskFolder = "CleanXWIN";

    private readonly IJobStore _store;
    private readonly IProcessRunner _processRunner;
    private readonly IAuditLogger _audit;
    private readonly IClock _clock;

    public WindowsSchedulerService(IJobStore store, IProcessRunner processRunner, IAuditLogger audit, IClock clock)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<ScheduledJob>> GetJobsAsync(CancellationToken cancellationToken = default) =>
        _store.GetAllAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<ScheduledJob> SaveJobAsync(ScheduledJob job, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);

        if (job.Action == JobAction.ApprovedCleanup && job.ApprovedCategoryIds.Count == 0)
        {
            // An automated cleanup with no approved category is meaningless and never allowed.
            job.Action = JobAction.ScanOnly;
        }

        if (job.State == JobState.Active)
        {
            var taskName = BuildTaskName(job);
            var registered = await RegisterTaskAsync(job, taskName, cancellationToken).ConfigureAwait(false);
            if (!registered)
            {
                throw new InvalidOperationException(
                    "The Windows Task Scheduler rejected the job. It was not saved. Check that Task Scheduler is available and that the time format is valid.");
            }

            job.WindowsTaskName = taskName;
        }

        await _store.SaveAsync(job, cancellationToken).ConfigureAwait(false);

        await _audit.LogAsync(new AuditEntry
        {
            Area = "Automation",
            Action = "SaveJob",
            Subject = job.Name,
            Outcome = "Success",
            Detail = $"{job.Kind} / {job.Action} / state={job.State}",
            CorrelationId = job.Id,
        }, cancellationToken).ConfigureAwait(false);

        return job;
    }

    /// <inheritdoc />
    public async Task<bool> SetJobStateAsync(string jobId, JobState state, CancellationToken cancellationToken = default)
    {
        var job = await _store.GetAsync(jobId, cancellationToken).ConfigureAwait(false);
        if (job is null)
        {
            return false;
        }

        var schtasks = SchtasksPath;

        if (state == JobState.Deleted)
        {
            return await DeleteJobAsync(jobId, cancellationToken).ConfigureAwait(false);
        }

        var taskName = job.WindowsTaskName ?? BuildTaskName(job);

        if (state == JobState.Paused)
        {
            if (job.State == JobState.Active)
            {
                var disabled = await _processRunner.RunAsync(new ProcessRunRequest
                {
                    FileName = schtasks,
                    Arguments = $"/Change /TN \"{taskName}\" /DISABLE",
                    TimeoutSeconds = 60,
                }, cancellationToken).ConfigureAwait(false);

                if (disabled.ExitCode != 0)
                {
                    return false;
                }
            }

            job.State = JobState.Paused;
        }
        else if (state == JobState.Active)
        {
            if (job.State == JobState.Paused && job.WindowsTaskName is not null)
            {
                var enabled = await _processRunner.RunAsync(new ProcessRunRequest
                {
                    FileName = schtasks,
                    Arguments = $"/Change /TN \"{taskName}\" /ENABLE",
                    TimeoutSeconds = 60,
                }, cancellationToken).ConfigureAwait(false);

                if (enabled.ExitCode != 0)
                {
                    // Task may have been removed outside the app; recreate it.
                    if (!await RegisterTaskAsync(job, taskName, cancellationToken).ConfigureAwait(false))
                    {
                        return false;
                    }
                }
            }
            else if (job.WindowsTaskName is null)
            {
                if (!await RegisterTaskAsync(job, taskName, cancellationToken).ConfigureAwait(false))
                {
                    return false;
                }
            }

            job.State = JobState.Active;
            job.WindowsTaskName = taskName;
        }

        await _store.SaveAsync(job, cancellationToken).ConfigureAwait(false);
        await _audit.LogAsync(new AuditEntry
        {
            Area = "Automation",
            Action = "SetJobState",
            Subject = job.Name,
            Outcome = "Success",
            Detail = state.ToString(),
            CorrelationId = job.Id,
        }, cancellationToken).ConfigureAwait(false);

        return true;
    }

    /// <inheritdoc />
    public async Task<bool> DeleteJobAsync(string jobId, CancellationToken cancellationToken = default)
    {
        var job = await _store.GetAsync(jobId, cancellationToken).ConfigureAwait(false);
        if (job is null)
        {
            return false;
        }

        var taskName = job.WindowsTaskName ?? BuildTaskName(job);
        var result = await _processRunner.RunAsync(new ProcessRunRequest
        {
            FileName = SchtasksPath,
            Arguments = $"/Delete /TN \"{taskName}\" /F",
            TimeoutSeconds = 60,
        }, cancellationToken).ConfigureAwait(false);

        // A missing task is acceptable: the record must still be removed.
        await _store.DeleteAsync(jobId, cancellationToken).ConfigureAwait(false);

        await _audit.LogAsync(new AuditEntry
        {
            Area = "Automation",
            Action = "DeleteJob",
            Subject = job.Name,
            Outcome = result.ExitCode == 0 ? "Success" : "Partial",
            Detail = result.CombinedOutput.Trim(),
            CorrelationId = job.Id,
        }, cancellationToken).ConfigureAwait(false);

        return true;
    }

    /// <inheritdoc />
    public async Task<string> GetHistoryAsync(CancellationToken cancellationToken = default)
    {
        var jobs = await _store.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var builder = new StringBuilder();

        if (jobs.Count == 0)
        {
            return "No automation job has been created yet.";
        }

        foreach (var job in jobs)
        {
            var nextRun = await QueryNextRunAsync(job, cancellationToken).ConfigureAwait(false);
            builder.AppendLine(FormattableString.Invariant(
                $"{job.Name} | {job.Kind} | {job.Action} | {job.State} | last run: {(job.LastRunUtc is null ? "never" : job.LastRunUtc.Value.ToLocalTime().ToString("g", CultureInfo.CurrentCulture))} | {job.LastRunOutcome ?? "no recorded outcome"} | next run: {nextRun}"));
        }

        return builder.ToString().TrimEnd();
    }

    private async Task<string> QueryNextRunAsync(ScheduledJob job, CancellationToken cancellationToken)
    {
        if (job.State != JobState.Active || job.WindowsTaskName is null)
        {
            return "not scheduled";
        }

        var result = await _processRunner.RunAsync(new ProcessRunRequest
        {
            FileName = SchtasksPath,
            Arguments = $"/Query /TN \"{job.WindowsTaskName}\" /FO LIST",
            TimeoutSeconds = 30,
        }, cancellationToken).ConfigureAwait(false);

        if (result.ExitCode != 0)
        {
            return "task not found";
        }

        foreach (var line in result.StandardOutput.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("Next Run Time:", StringComparison.OrdinalIgnoreCase))
            {
                return trimmed["Next Run Time:".Length..].Trim();
            }
        }

        return "unknown";
    }

    private async Task<bool> RegisterTaskAsync(ScheduledJob job, string taskName, CancellationToken cancellationToken)
    {
        var executable = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executable))
        {
            return false;
        }

        var time = NormalizeTime(job.TimeOfDay);
        var schedule = job.Kind switch
        {
            ScheduleKind.Daily => $"/SC DAILY /ST {time}",
            ScheduleKind.Weekly => $"/SC WEEKLY /D {WeekdayName(job.DayOfWeek)} /ST {time}",
            ScheduleKind.Monthly => $"/SC MONTHLY /D {Math.Clamp(job.DayOfMonth, 1, 28)} /ST {time}",
            _ => $"/SC HOURLY /MO {CustomIntervalHours(job)} /ST {time}",
        };

        var arguments = $"/Create /TN \"{taskName}\" /TR \"\\\"{executable}\\\" --automation-run {job.Id}\" {schedule} /RL LIMITED /F";

        var result = await _processRunner.RunAsync(new ProcessRunRequest
        {
            FileName = SchtasksPath,
            Arguments = arguments,
            TimeoutSeconds = 90,
        }, cancellationToken).ConfigureAwait(false);

        await _audit.LogAsync(new AuditEntry
        {
            Area = "Automation",
            Action = "RegisterTask",
            Subject = taskName,
            Outcome = result.ExitCode == 0 ? "Success" : "Failed",
            Detail = result.CombinedOutput.Trim(),
            CorrelationId = job.Id,
        }, cancellationToken).ConfigureAwait(false);

        return result.ExitCode == 0;
    }

    private static string BuildTaskName(ScheduledJob job)
    {
        var safeName = new string(job.Name.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' ? c : '_').ToArray()).Trim();
        if (safeName.Length == 0)
        {
            safeName = "Job";
        }

        if (safeName.Length > 60)
        {
            safeName = safeName[..60];
        }

        return $"{TaskFolder}\\{safeName} ({job.Id[..Math.Min(6, job.Id.Length)]})";
    }

    private static string NormalizeTime(string? value)
    {
        if (TimeSpan.TryParse(value, CultureInfo.InvariantCulture, out var parsed) && parsed >= TimeSpan.Zero && parsed < TimeSpan.FromDays(1))
        {
            return parsed.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
        }

        return "03:00";
    }

    private static string WeekdayName(int dayOfWeek) => Math.Clamp(dayOfWeek, 0, 6) switch
    {
        0 => "SUN",
        1 => "MON",
        2 => "TUE",
        3 => "WED",
        4 => "THU",
        5 => "FRI",
        _ => "SAT",
    };

    private static int CustomIntervalHours(ScheduledJob job)
    {
        if (int.TryParse(job.CustomCron, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours))
        {
            return Math.Clamp(hours, 1, 23);
        }

        return 6;
    }

    private static string SchtasksPath => Path.Combine(Environment.SystemDirectory, "schtasks.exe");
}
