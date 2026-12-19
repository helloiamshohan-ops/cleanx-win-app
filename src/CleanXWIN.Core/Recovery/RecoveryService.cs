namespace CleanXWIN.Core.Recovery;

using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>Backup and recovery orchestration over the quarantine store.</summary>
public sealed class RecoveryService : IRecoveryService
{
    private readonly IQuarantineService _quarantine;
    private readonly ISettingsService _settings;
    private readonly IAppDataStore _appData;
    private readonly IAuditLogger _audit;
    private readonly IClock _clock;

    public RecoveryService(IQuarantineService quarantine, ISettingsService settings, IAppDataStore appData, IAuditLogger audit, IClock clock)
    {
        _quarantine = quarantine ?? throw new ArgumentNullException(nameof(quarantine));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _appData = appData ?? throw new ArgumentNullException(nameof(appData));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<QuarantineItem>> GetQuarantineInventoryAsync(CancellationToken cancellationToken) =>
        _quarantine.GetItemsAsync(cancellationToken);

    /// <inheritdoc />
    public Task<RestoreResult> RestoreAsync(string quarantineId, CancellationToken cancellationToken) =>
        _quarantine.RestoreAsync(quarantineId, cancellationToken);

    /// <inheritdoc />
    public Task<PurgePlan> EvaluateExpiredAsync(CancellationToken cancellationToken) =>
        _quarantine.EvaluatePurgeAsync(_settings.Current.QuarantineRetentionDays, cancellationToken);

    /// <inheritdoc />
    public async Task<int> PurgeExpiredAsync(bool userConfirmed, CancellationToken cancellationToken)
    {
        if (!userConfirmed)
        {
            throw new InvalidOperationException("Purging quarantined data permanently requires explicit confirmation.");
        }

        var plan = await EvaluateExpiredAsync(cancellationToken).ConfigureAwait(false);
        var purged = 0;

        foreach (var item in plan.ExpiredItems)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var ok = await _quarantine.PurgeAsync(item.Id, cancellationToken).ConfigureAwait(false);
            if (ok)
            {
                purged++;
            }
        }

        await _audit.LogAsync(new AuditEntry
        {
            Area = "Recovery",
            Action = "PurgeExpired",
            Subject = $"{purged} item(s)",
            Outcome = "Success",
            Detail = $"{plan.TotalBytes} bytes permanently removed after retention of {_settings.Current.QuarantineRetentionDays} day(s).",
        }, cancellationToken).ConfigureAwait(false);

        return purged;
    }

    /// <inheritdoc />
    public async Task<string> CreateDatabaseBackupAsync(CancellationToken cancellationToken)
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CleanXWIN",
            "backups");

        var path = await _appData.CreateBackupAsync(directory, cancellationToken).ConfigureAwait(false);

        await _audit.LogAsync(new AuditEntry
        {
            Area = "Recovery",
            Action = "BackupDatabase",
            Subject = path,
            Outcome = "Success",
            Detail = "SQLite database snapshot created.",
        }, cancellationToken).ConfigureAwait(false);

        return path;
    }
}
