namespace CleanXWIN.Data;

using System.Text.Json;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>Automation job persistence (job definition stored as JSON, state as a column).</summary>
public sealed class SqliteJobStore : IJobStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private readonly SqliteDatabase _database;

    public SqliteJobStore(SqliteDatabase database)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ScheduledJob>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var results = new List<ScheduledJob>();
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Json FROM ScheduledJobs ORDER BY UpdatedUtc DESC;";

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var job = Deserialize(reader.GetString(0));
            if (job is not null)
            {
                results.Add(job);
            }
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<ScheduledJob?> GetAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Json FROM ScheduledJobs WHERE Id = $id LIMIT 1;";
        command.Parameters.AddWithValue("$id", id);

        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value is null or DBNull ? null : Deserialize(value.ToString() ?? string.Empty);
    }

    /// <inheritdoc />
    public async Task SaveAsync(ScheduledJob job, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ScheduledJobs (Id, Json, State, UpdatedUtc) VALUES ($id, $json, $state, $updated)
            ON CONFLICT(Id) DO UPDATE SET Json = excluded.Json, State = excluded.State, UpdatedUtc = excluded.UpdatedUtc;
            """;
        command.Parameters.AddWithValue("$id", job.Id);
        command.Parameters.AddWithValue("$json", JsonSerializer.Serialize(job, JsonOptions));
        command.Parameters.AddWithValue("$state", (int)job.State);
        command.Parameters.AddWithValue("$updated", SqliteDatabase.ToDb(DateTime.UtcNow));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM ScheduledJobs WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static ScheduledJob? Deserialize(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<ScheduledJob>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
