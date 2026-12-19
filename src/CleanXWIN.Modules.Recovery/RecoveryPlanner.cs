namespace CleanXWIN.Modules.Recovery;

using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>Quarantine items grouped by the session that created them.</summary>
public sealed class QuarantineSession
{
    public string SessionId { get; init; } = string.Empty;
    public DateTime CreatedUtc { get; init; }
    public List<QuarantineItem> Items { get; } = new();
    public long TotalBytes => Items.Sum(i => i.SizeBytes);
    public int RestorableCount => Items.Count(i => i.State == QuarantineState.Quarantined);
    public bool IsExpired { get; init; }
}

/// <summary>Inventory view of the quarantine store with retention warnings.</summary>
public sealed class RecoveryInventory
{
    public List<QuarantineSession> Sessions { get; } = new();
    public int TotalItems { get; set; }
    public long TotalBytes { get; set; }
    public int RestorableItems { get; set; }
    public int ExpiredItems { get; set; }
    public long ExpiredBytes { get; set; }
    public int RetentionDays { get; set; }
}

/// <summary>
/// Builds the recovery view. It also states plainly what CleanX WIN can and cannot reverse:
/// quarantined files can be restored and verified; anything purged after retention cannot.
/// </summary>
public sealed class RecoveryPlanner
{
    private readonly IRecoveryService _recovery;
    private readonly ISettingsService _settings;
    private readonly IClock _clock;

    public RecoveryPlanner(IRecoveryService recovery, ISettingsService settings, IClock clock)
    {
        _recovery = recovery ?? throw new ArgumentNullException(nameof(recovery));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <summary>Loads the full inventory with retention status.</summary>
    public async Task<RecoveryInventory> GetInventoryAsync(CancellationToken cancellationToken = default)
    {
        var items = await _recovery.GetQuarantineInventoryAsync(cancellationToken).ConfigureAwait(false);
        var retention = Math.Max(0, _settings.Current.QuarantineRetentionDays);
        var threshold = _clock.UtcNow.AddDays(-retention);

        var inventory = new RecoveryInventory
        {
            TotalItems = items.Count,
            TotalBytes = items.Sum(i => i.SizeBytes),
            RestorableItems = items.Count(i => i.State == QuarantineState.Quarantined),
            RetentionDays = retention,
        };

        foreach (var group in items.GroupBy(i => string.IsNullOrEmpty(i.SessionId) ? "unknown" : i.SessionId))
        {
            var session = new QuarantineSession
            {
                SessionId = group.Key,
                CreatedUtc = group.Min(i => i.QuarantinedUtc),
                IsExpired = group.All(i => i.QuarantinedUtc < threshold && i.State == QuarantineState.Quarantined),
            };

            session.Items.AddRange(group.OrderBy(i => i.OriginalPath));
            inventory.Sessions.Add(session);
        }

        inventory.ExpiredItems = items.Count(i => i.State == QuarantineState.Quarantined && i.QuarantinedUtc < threshold);
        inventory.ExpiredBytes = items.Where(i => i.State == QuarantineState.Quarantined && i.QuarantinedUtc < threshold).Sum(i => i.SizeBytes);

        return inventory;
    }

    /// <summary>Restores a single item and reports the verified outcome.</summary>
    public Task<RestoreResult> RestoreAsync(string quarantineId, CancellationToken cancellationToken = default) =>
        _recovery.RestoreAsync(quarantineId, cancellationToken);

    /// <summary>Permanently removes expired items. Requires explicit confirmation.</summary>
    public Task<int> PurgeExpiredAsync(bool confirmed, CancellationToken cancellationToken = default) =>
        _recovery.PurgeExpiredAsync(confirmed, cancellationToken);

    /// <summary>Static description of the recovery guarantees, shown on the page.</summary>
    public static string RecoveryPolicySummary =>
        "CleanX WIN moves removed files into a quarantine store instead of deleting them. Each item keeps its original path and a "
        + "SHA-256 hash, so a restore can be verified byte-for-byte. Items older than the retention period may be permanently "
        + "removed after an explicit confirmation. System Restore is not used and cannot be guaranteed to undo a cleanup, so it is "
        + "not offered as a recovery path.";
}
