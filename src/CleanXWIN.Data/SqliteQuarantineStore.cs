namespace CleanXWIN.Data;

using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using Microsoft.Data.Sqlite;

/// <summary>Quarantine records and audit entries.</summary>
public sealed class SqliteQuarantineStore : IQuarantineStore, IAuditStore
{
    private readonly SqliteDatabase _database;

    public SqliteQuarantineStore(SqliteDatabase database)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
    }

    /// <inheritdoc />
    public async Task AddAsync(QuarantineItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO QuarantineItems
            (Id, OriginalPath, StoredPath, SizeBytes, Sha256, QuarantinedUtc, RestoredUtc, PurgedUtc, State, SessionId, CategoryId, Note)
            VALUES ($id, $original, $stored, $size, $hash, $quarantined, $restored, $purged, $state, $session, $category, $note);
            """;
        Bind(command, item);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task UpdateAsync(QuarantineItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE QuarantineItems
            SET State = $state, RestoredUtc = $restored, PurgedUtc = $purged, Note = $note
            WHERE Id = $id;
            """;
        command.Parameters.AddWithValue("$id", item.Id);
        command.Parameters.AddWithValue("$state", (int)item.State);
        SqliteDatabase.AddNullable(command, "$restored", item.RestoredUtc is null ? null : SqliteDatabase.ToDb(item.RestoredUtc.Value));
        SqliteDatabase.AddNullable(command, "$purged", item.PurgedUtc is null ? null : SqliteDatabase.ToDb(item.PurgedUtc.Value));
        SqliteDatabase.AddNullable(command, "$note", item.Note);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<QuarantineItem?> GetAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = SelectAll + " WHERE Id = $id LIMIT 1;";
        command.Parameters.AddWithValue("$id", id);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Map(reader) : null;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<QuarantineItem>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var results = new List<QuarantineItem>();
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = SelectAll + " ORDER BY QuarantinedUtc DESC;";

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(Map(reader));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<QuarantineItem>> GetExpiredAsync(DateTime olderThanUtc, CancellationToken cancellationToken = default)
    {
        var results = new List<QuarantineItem>();
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = SelectAll + " WHERE State = 0 AND QuarantinedUtc < $threshold ORDER BY QuarantinedUtc ASC;";
        command.Parameters.AddWithValue("$threshold", SqliteDatabase.ToDb(olderThanUtc));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(Map(reader));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task AppendAsync(AuditEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO AuditLogs (TimestampUtc, Area, Action, Subject, Outcome, Detail, CorrelationId)
            VALUES ($timestamp, $area, $action, $subject, $outcome, $detail, $correlation);
            """;
        command.Parameters.AddWithValue("$timestamp", SqliteDatabase.ToDb(entry.TimestampUtc));
        command.Parameters.AddWithValue("$area", entry.Area);
        command.Parameters.AddWithValue("$action", entry.Action);
        SqliteDatabase.AddNullable(command, "$subject", entry.Subject);
        command.Parameters.AddWithValue("$outcome", entry.Outcome);
        SqliteDatabase.AddNullable(command, "$detail", entry.Detail);
        SqliteDatabase.AddNullable(command, "$correlation", entry.CorrelationId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AuditEntry>> GetRecentAsync(int count, CancellationToken cancellationToken = default)
    {
        var results = new List<AuditEntry>();
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, TimestampUtc, Area, Action, Subject, Outcome, Detail, CorrelationId
            FROM AuditLogs ORDER BY Id DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", Math.Max(1, count));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new AuditEntry
            {
                Id = reader.GetInt64(0),
                TimestampUtc = SqliteDatabase.FromDb(reader.GetValue(1)),
                Area = reader.GetString(2),
                Action = reader.GetString(3),
                Subject = reader.IsDBNull(4) ? null : reader.GetString(4),
                Outcome = reader.GetString(5),
                Detail = reader.IsDBNull(6) ? null : reader.GetString(6),
                CorrelationId = reader.IsDBNull(7) ? null : reader.GetString(7),
            });
        }

        return results;
    }

    private const string SelectAll = """
        SELECT Id, OriginalPath, StoredPath, SizeBytes, Sha256, QuarantinedUtc, RestoredUtc, PurgedUtc, State, SessionId, CategoryId, Note
        FROM QuarantineItems
        """;

    private static void Bind(SqliteCommand command, QuarantineItem item)
    {
        command.Parameters.AddWithValue("$id", item.Id);
        command.Parameters.AddWithValue("$original", item.OriginalPath);
        command.Parameters.AddWithValue("$stored", item.StoredPath);
        command.Parameters.AddWithValue("$size", item.SizeBytes);
        command.Parameters.AddWithValue("$hash", item.Sha256);
        command.Parameters.AddWithValue("$quarantined", SqliteDatabase.ToDb(item.QuarantinedUtc));
        SqliteDatabase.AddNullable(command, "$restored", item.RestoredUtc is null ? null : SqliteDatabase.ToDb(item.RestoredUtc.Value));
        SqliteDatabase.AddNullable(command, "$purged", item.PurgedUtc is null ? null : SqliteDatabase.ToDb(item.PurgedUtc.Value));
        command.Parameters.AddWithValue("$state", (int)item.State);
        command.Parameters.AddWithValue("$session", item.SessionId);
        command.Parameters.AddWithValue("$category", item.CategoryId);
        SqliteDatabase.AddNullable(command, "$note", item.Note);
    }

    private static QuarantineItem Map(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        OriginalPath = reader.GetString(1),
        StoredPath = reader.GetString(2),
        SizeBytes = reader.GetInt64(3),
        Sha256 = reader.GetString(4),
        QuarantinedUtc = SqliteDatabase.FromDb(reader.GetValue(5)),
        RestoredUtc = reader.IsDBNull(6) ? null : SqliteDatabase.FromDb(reader.GetValue(6)),
        PurgedUtc = reader.IsDBNull(7) ? null : SqliteDatabase.FromDb(reader.GetValue(7)),
        State = (QuarantineState)reader.GetInt32(8),
        SessionId = reader.GetString(9),
        CategoryId = reader.GetString(10),
        Note = reader.IsDBNull(11) ? null : reader.GetString(11),
    };
}
