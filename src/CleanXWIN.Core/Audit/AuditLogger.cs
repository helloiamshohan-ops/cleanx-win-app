namespace CleanXWIN.Core.Audit;

using System.Text;
using System.Text.Json;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>
/// Append-only audit trail. Entries are written to SQLite and mirrored to a rolling JSONL file
/// so a database problem can never lose the record of a destructive operation. Logging failures
/// are swallowed deliberately: auditing must never break the operation it describes.
/// </summary>
public sealed class AuditLogger : IAuditLogger
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private readonly IAuditStore _store;
    private readonly IPlatformInfo _platform;
    private readonly IClock _clock;
    private readonly SemaphoreSlim _fileGate = new(1, 1);

    public AuditLogger(IAuditStore store, IPlatformInfo platform, IClock clock)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _platform = platform ?? throw new ArgumentNullException(nameof(platform));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <inheritdoc />
    public async Task LogAsync(AuditEntry entry, CancellationToken cancellationToken = default)
    {
        if (entry is null)
        {
            return;
        }

        try
        {
            await _store.AppendAsync(entry, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Persistence failures are reflected in the file log only.
        }

        try
        {
            await AppendToFileAsync(entry, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Deliberately ignored - see class summary.
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<AuditEntry>> GetRecentAsync(int count, CancellationToken cancellationToken = default) =>
        _store.GetRecentAsync(count, cancellationToken);

    private async Task AppendToFileAsync(AuditEntry entry, CancellationToken cancellationToken)
    {
        var directory = Path.Combine(_platform.AppDataDirectory, "logs");
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, $"audit-{_clock.UtcNow:yyyyMMdd}.jsonl");

        var line = JsonSerializer.Serialize(new
        {
            entry.TimestampUtc,
            entry.Area,
            entry.Action,
            entry.Subject,
            entry.Outcome,
            entry.Detail,
            entry.CorrelationId,
        }, JsonOptions);

        await _fileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await File.AppendAllTextAsync(file, line + Environment.NewLine, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _fileGate.Release();
        }
    }
}

/// <summary>Audit sink that keeps nothing; used by tests and design-time hosts.</summary>
public sealed class NullAuditLogger : IAuditLogger
{
    /// <inheritdoc />
    public Task LogAsync(AuditEntry entry, CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <inheritdoc />
    public Task<IReadOnlyList<AuditEntry>> GetRecentAsync(int count, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<AuditEntry>>(Array.Empty<AuditEntry>());
}
