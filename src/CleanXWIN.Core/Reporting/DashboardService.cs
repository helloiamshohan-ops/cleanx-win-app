namespace CleanXWIN.Core.Reporting;

using System.Globalization;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using CleanXWIN.Shared;

/// <summary>
/// Aggregates the dashboard from live measurements and persisted history. The health score is a
/// documented, deterministic formula over real facts - it is never a decorative animation value.
/// </summary>
public sealed class DashboardService : IDashboardService
{
    private readonly ISystemInfoService _systemInfo;
    private readonly IScanHistoryStore _scanHistory;
    private readonly ICleanupHistoryStore _cleanupHistory;
    private readonly IQuarantineStore _quarantineStore;
    private readonly ISettingsService _settings;
    private readonly IClock _clock;

    public DashboardService(
        ISystemInfoService systemInfo,
        IScanHistoryStore scanHistory,
        ICleanupHistoryStore cleanupHistory,
        IQuarantineStore quarantineStore,
        ISettingsService settings,
        IClock clock)
    {
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
        _scanHistory = scanHistory ?? throw new ArgumentNullException(nameof(scanHistory));
        _cleanupHistory = cleanupHistory ?? throw new ArgumentNullException(nameof(cleanupHistory));
        _quarantineStore = quarantineStore ?? throw new ArgumentNullException(nameof(quarantineStore));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <inheritdoc />
    public async Task<DashboardSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default)
    {
        var system = await _systemInfo.GetSnapshotAsync(cancellationToken).ConfigureAwait(false);
        var lastScan = await _scanHistory.GetLastScanUtcAsync(cancellationToken).ConfigureAwait(false);
        var lastCleanup = await _cleanupHistory.GetLastCleanupUtcAsync(cancellationToken).ConfigureAwait(false);
        var recovered = await _cleanupHistory.GetLifetimeRecoveredBytesAsync(cancellationToken).ConfigureAwait(false);
        var recent = await _cleanupHistory.GetRecentCleanupsAsync(5, cancellationToken).ConfigureAwait(false);
        var quarantined = await _quarantineStore.GetAllAsync(cancellationToken).ConfigureAwait(false);

        var activeQuarantine = quarantined.Where(q => q.State == QuarantineState.Quarantined).ToList();

        // Health score: 100 points, three real inputs, no invented metrics.
        var score = 100;
        var primaryDisk = system.Disks.FirstOrDefault(d => d.IsReady);
        if (primaryDisk is not null)
        {
            if (primaryDisk.UsedPercent >= 95)
            {
                score -= 35;
            }
            else if (primaryDisk.UsedPercent >= 90)
            {
                score -= 25;
            }
            else if (primaryDisk.UsedPercent >= 80)
            {
                score -= 12;
            }
        }

        if (system.MemoryLoadPercent >= 90)
        {
            score -= 15;
        }
        else if (system.MemoryLoadPercent >= 75)
        {
            score -= 8;
        }

        if (lastScan is null)
        {
            score -= 20;
        }
        else if ((_clock.UtcNow - lastScan.Value).TotalDays > 30)
        {
            score -= 10;
        }

        score = Math.Clamp(score, 0, 100);

        var snapshot = new DashboardSnapshot
        {
            System = system,
            LastScanUtc = lastScan,
            LastCleanupUtc = lastCleanup,
            LifetimeRecoveredBytes = recovered,
            QuarantinedItems = activeQuarantine.Count,
            QuarantinedBytes = activeQuarantine.Sum(q => q.SizeBytes),
            HealthScore = score,
            HealthSummary = DescribeHealth(score),
            RecentCleanups = recent.ToList(),
        };

        if (primaryDisk is not null)
        {
            snapshot.Highlights.Add(new DiagnosticItem
            {
                Title = "System drive usage",
                Status = primaryDisk.UsedPercent >= 90 ? "Low free space" : "Healthy",
                Detail = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} free of {1} ({2:0.#}% used)",
                    Humanize.Bytes(primaryDisk.FreeBytes),
                    Humanize.Bytes(primaryDisk.TotalBytes),
                    primaryDisk.UsedPercent),
                Severity = primaryDisk.UsedPercent >= 90 ? FindingSeverity.High : FindingSeverity.Informational,
            });
        }

        snapshot.Highlights.Add(new DiagnosticItem
        {
            Title = "Memory pressure",
            Status = system.MemoryLoadPercent >= 85 ? "High" : "Normal",
            Detail = string.Format(
                CultureInfo.InvariantCulture,
                "{0:0.#}% in use - {1} available",
                system.MemoryLoadPercent,
                Humanize.Bytes((long)system.AvailablePhysicalMemoryBytes)),
            Severity = system.MemoryLoadPercent >= 85 ? FindingSeverity.Medium : FindingSeverity.Informational,
        });

        snapshot.Highlights.Add(new DiagnosticItem
        {
            Title = "Last scan",
            Status = Humanize.Relative(lastScan),
            Detail = lastScan is null
                ? "No scan has been recorded on this machine yet."
                : "Most recent completed Smart Scan.",
        });

        if (activeQuarantine.Count > 0)
        {
            snapshot.Highlights.Add(new DiagnosticItem
            {
                Title = "Quarantined data",
                Status = $"{activeQuarantine.Count} item(s)",
                Detail = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} is held in quarantine and can still be restored. Retention is {1} day(s).",
                    Humanize.Bytes(snapshot.QuarantinedBytes),
                    _settings.Current.QuarantineRetentionDays),
                Severity = FindingSeverity.Informational,
            });
        }

        return snapshot;
    }

    private static string DescribeHealth(int score) => score switch
    {
        >= 90 => "Excellent - this PC is in great shape.",
        >= 75 => "Good - a routine scan keeps it tidy.",
        >= 55 => "Fair - free up some space when convenient.",
        >= 35 => "Needs attention - storage or memory pressure detected.",
        _ => "Critical - act on the highlighted findings.",
    };
}
