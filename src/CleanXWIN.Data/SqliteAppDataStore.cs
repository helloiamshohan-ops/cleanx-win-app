namespace CleanXWIN.Data;

using System.Text.Json;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using Microsoft.Data.Sqlite;

/// <summary>Settings, reports, audit reads and database maintenance.</summary>
public sealed class SqliteAppDataStore : IAppDataStore
{
    private const string SettingsKey = "appsettings";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private readonly SqliteDatabase _database;

    public SqliteAppDataStore(SqliteDatabase database)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
    }

    /// <inheritdoc />
    public async Task<AppSettings?> LoadSettingsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Value FROM AppSettings WHERE Key = $key LIMIT 1;";
        command.Parameters.AddWithValue("$key", SettingsKey);

        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (result is null or DBNull)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<AppSettings>(result.ToString() ?? "{}", JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task SaveSettingsAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO AppSettings (Key, Value, UpdatedUtc) VALUES ($key, $value, $updated)
            ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value, UpdatedUtc = excluded.UpdatedUtc;
            """;
        command.Parameters.AddWithValue("$key", SettingsKey);
        command.Parameters.AddWithValue("$value", JsonSerializer.Serialize(settings, JsonOptions));
        command.Parameters.AddWithValue("$updated", SqliteDatabase.ToDb(settings.UpdatedUtc));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task SaveReportAsync(ReportRecord record, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR REPLACE INTO ReportHistory (Id, Kind, Title, FilePath, Format, SizeBytes, CreatedUtc)
            VALUES ($id, $kind, $title, $path, $format, $size, $created);
            """;
        command.Parameters.AddWithValue("$id", record.Id);
        command.Parameters.AddWithValue("$kind", record.Kind);
        command.Parameters.AddWithValue("$title", record.Title);
        command.Parameters.AddWithValue("$path", record.FilePath);
        command.Parameters.AddWithValue("$format", record.Format);
        command.Parameters.AddWithValue("$size", record.SizeBytes);
        command.Parameters.AddWithValue("$created", SqliteDatabase.ToDb(record.CreatedUtc));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ReportRecord>> GetReportsAsync(int count, CancellationToken cancellationToken = default)
    {
        var results = new List<ReportRecord>();
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Kind, Title, FilePath, Format, SizeBytes, CreatedUtc FROM ReportHistory ORDER BY CreatedUtc DESC LIMIT $limit;";
        command.Parameters.AddWithValue("$limit", Math.Max(1, count));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new ReportRecord
            {
                Id = reader.GetString(0),
                Kind = reader.GetString(1),
                Title = reader.GetString(2),
                FilePath = reader.GetString(3),
                Format = reader.GetString(4),
                SizeBytes = reader.GetInt64(5),
                CreatedUtc = SqliteDatabase.FromDb(reader.GetValue(6)),
            });
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AuditEntry>> GetAuditLogAsync(int count, CancellationToken cancellationToken = default)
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

    /// <inheritdoc />
    public Task<string> CreateBackupAsync(string destinationDirectory, CancellationToken cancellationToken = default) =>
        _database.BackupToAsync(destinationDirectory, cancellationToken);

    /// <inheritdoc />
    public Task<bool> CheckIntegrityAsync(CancellationToken cancellationToken = default) => _database.CheckIntegrityAsync(cancellationToken);

    /// <inheritdoc />
    public Task<int> GetSchemaVersionAsync(CancellationToken cancellationToken = default) => _database.ReadSchemaVersionAsync(cancellationToken);
}
