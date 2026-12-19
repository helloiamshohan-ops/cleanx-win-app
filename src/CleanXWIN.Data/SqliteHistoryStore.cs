namespace CleanXWIN.Data;

using System.Globalization;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using Microsoft.Data.Sqlite;

/// <summary>Scan and cleanup history with transactional writes and truthful aggregates.</summary>
public sealed class SqliteHistoryStore : IScanHistoryStore, ICleanupHistoryStore
{
    private readonly SqliteDatabase _database;

    public SqliteHistoryStore(SqliteDatabase database)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
    }

    /// <inheritdoc />
    public async Task SaveScanAsync(ScanSessionRecord record, IReadOnlyList<ScanItem> items, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(items);

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (var session = connection.CreateCommand())
        {
            session.Transaction = transaction;
            session.CommandText = """
                INSERT OR REPLACE INTO ScanSessions
                (SessionId, StartedUtc, CompletedUtc, TotalBytes, TotalFiles, TotalSkipped, ErrorCount, IsCancelled, Trigger, CategorySummary)
                VALUES ($id, $started, $completed, $bytes, $files, $skipped, $errors, $cancelled, $trigger, $summary);
                """;
            session.Parameters.AddWithValue("$id", record.SessionId);
            session.Parameters.AddWithValue("$started", SqliteDatabase.ToDb(record.StartedUtc));
            session.Parameters.AddWithValue("$completed", SqliteDatabase.ToDb(record.CompletedUtc));
            session.Parameters.AddWithValue("$bytes", record.TotalBytes);
            session.Parameters.AddWithValue("$files", record.TotalFiles);
            session.Parameters.AddWithValue("$skipped", record.TotalSkipped);
            session.Parameters.AddWithValue("$errors", record.ErrorCount);
            session.Parameters.AddWithValue("$cancelled", record.IsCancelled ? 1 : 0);
            session.Parameters.AddWithValue("$trigger", record.Trigger);
            session.Parameters.AddWithValue("$summary", record.CategorySummary);
            await session.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (items.Count > 0)
        {
            await using var itemCommand = connection.CreateCommand();
            itemCommand.Transaction = transaction;
            itemCommand.CommandText = """
                INSERT INTO ScanItems (SessionId, Path, SizeBytes, CategoryId, RuleId, SafetyLevel, IsEligible, SkipReason)
                VALUES ($session, $path, $size, $category, $rule, $safety, $eligible, $skip);
                """;

            itemCommand.Parameters.AddWithValue("$session", record.SessionId);
            itemCommand.Parameters.AddWithValue("$path", string.Empty);
            itemCommand.Parameters.AddWithValue("$size", 0L);
            itemCommand.Parameters.AddWithValue("$category", string.Empty);
            itemCommand.Parameters.AddWithValue("$rule", string.Empty);
            itemCommand.Parameters.AddWithValue("$safety", 0L);
            itemCommand.Parameters.AddWithValue("$eligible", 1L);
            itemCommand.Parameters.AddWithValue("$skip", 0L);

            var pPath = itemCommand.Parameters["$path"];
            var pSize = itemCommand.Parameters["$size"];
            var pCategory = itemCommand.Parameters["$category"];
            var pRule = itemCommand.Parameters["$rule"];
            var pSafety = itemCommand.Parameters["$safety"];
            var pEligible = itemCommand.Parameters["$eligible"];
            var pSkip = itemCommand.Parameters["$skip"];

            foreach (var item in items.Take(20000))
            {
                pPath.Value = item.Path;
                pSize.Value = item.SizeBytes;
                pCategory.Value = item.CategoryId;
                pRule.Value = item.RuleId;
                pSafety.Value = (int)item.SafetyLevel;
                pEligible.Value = item.IsEligible ? 1 : 0;
                pSkip.Value = (int)item.SkipReason;
                await itemCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ScanSessionRecord>> GetRecentScansAsync(int count, CancellationToken cancellationToken = default)
    {
        var results = new List<ScanSessionRecord>();
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT SessionId, StartedUtc, CompletedUtc, TotalBytes, TotalFiles, TotalSkipped, ErrorCount, IsCancelled, Trigger, CategorySummary
            FROM ScanSessions ORDER BY CompletedUtc DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", Math.Max(1, count));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new ScanSessionRecord
            {
                SessionId = reader.GetString(0),
                StartedUtc = SqliteDatabase.FromDb(reader.GetValue(1)),
                CompletedUtc = SqliteDatabase.FromDb(reader.GetValue(2)),
                TotalBytes = reader.GetInt64(3),
                TotalFiles = reader.GetInt32(4),
                TotalSkipped = reader.GetInt32(5),
                ErrorCount = reader.GetInt32(6),
                IsCancelled = reader.GetInt32(7) != 0,
                Trigger = reader.GetString(8),
                CategorySummary = reader.GetString(9),
            });
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<DateTime?> GetLastScanUtcAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT MAX(CompletedUtc) FROM ScanSessions;";
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value is null or DBNull ? null : SqliteDatabase.FromDb(value);
    }

    /// <inheritdoc />
    public async Task SaveCleanupAsync(CleanupSessionRecord record, IReadOnlyList<CleanupItemResult> operations, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(operations);

        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (var session = connection.CreateCommand())
        {
            session.Transaction = transaction;
            session.CommandText = """
                INSERT OR REPLACE INTO CleanupSessions
                (SessionId, ScanSessionId, StartedUtc, CompletedUtc, RecoveredBytes, FailedBytes, SkippedBytes,
                 Succeeded, Failed, Skipped, Mode, IsCancelled, Trigger, CategorySummary)
                VALUES ($id, $scan, $started, $completed, $recovered, $failedBytes, $skippedBytes,
                        $succeeded, $failed, $skipped, $mode, $cancelled, $trigger, $summary);
                """;
            session.Parameters.AddWithValue("$id", record.SessionId);
            session.Parameters.AddWithValue("$scan", record.ScanSessionId);
            session.Parameters.AddWithValue("$started", SqliteDatabase.ToDb(record.StartedUtc));
            session.Parameters.AddWithValue("$completed", SqliteDatabase.ToDb(record.CompletedUtc));
            session.Parameters.AddWithValue("$recovered", record.RecoveredBytes);
            session.Parameters.AddWithValue("$failedBytes", record.FailedBytes);
            session.Parameters.AddWithValue("$skippedBytes", record.SkippedBytes);
            session.Parameters.AddWithValue("$succeeded", record.Succeeded);
            session.Parameters.AddWithValue("$failed", record.Failed);
            session.Parameters.AddWithValue("$skipped", record.Skipped);
            session.Parameters.AddWithValue("$mode", (int)record.Mode);
            session.Parameters.AddWithValue("$cancelled", record.IsCancelled ? 1 : 0);
            session.Parameters.AddWithValue("$trigger", record.Trigger);
            session.Parameters.AddWithValue("$summary", record.CategorySummary);
            await session.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (operations.Count > 0)
        {
            await using var operation = connection.CreateCommand();
            operation.Transaction = transaction;
            operation.CommandText = """
                INSERT INTO CleanupOperations (SessionId, Path, SizeBytes, CategoryId, Outcome, Message, QuarantineId)
                VALUES ($session, $path, $size, $category, $outcome, $message, $quarantine);
                """;

            operation.Parameters.AddWithValue("$session", record.SessionId);
            operation.Parameters.AddWithValue("$path", string.Empty);
            operation.Parameters.AddWithValue("$size", 0L);
            operation.Parameters.AddWithValue("$category", string.Empty);
            operation.Parameters.AddWithValue("$outcome", 0L);
            operation.Parameters.AddWithValue("$message", DBNull.Value);
            operation.Parameters.AddWithValue("$quarantine", DBNull.Value);

            var pPath = operation.Parameters["$path"];
            var pSize = operation.Parameters["$size"];
            var pCategory = operation.Parameters["$category"];
            var pOutcome = operation.Parameters["$outcome"];
            var pMessage = operation.Parameters["$message"];
            var pQuarantine = operation.Parameters["$quarantine"];

            foreach (var item in operations.Take(20000))
            {
                pPath.Value = item.Path;
                pSize.Value = item.SizeBytes;
                pCategory.Value = item.CategoryId;
                pOutcome.Value = (int)item.Outcome;
                pMessage.Value = (object?)item.Message ?? DBNull.Value;
                pQuarantine.Value = (object?)item.QuarantineId ?? DBNull.Value;
                await operation.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CleanupSessionRecord>> GetRecentCleanupsAsync(int count, CancellationToken cancellationToken = default)
    {
        var results = new List<CleanupSessionRecord>();
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT SessionId, ScanSessionId, StartedUtc, CompletedUtc, RecoveredBytes, FailedBytes, SkippedBytes,
                   Succeeded, Failed, Skipped, Mode, IsCancelled, Trigger, CategorySummary
            FROM CleanupSessions ORDER BY CompletedUtc DESC LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", Math.Max(1, count));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new CleanupSessionRecord
            {
                SessionId = reader.GetString(0),
                ScanSessionId = reader.GetString(1),
                StartedUtc = SqliteDatabase.FromDb(reader.GetValue(2)),
                CompletedUtc = SqliteDatabase.FromDb(reader.GetValue(3)),
                RecoveredBytes = reader.GetInt64(4),
                FailedBytes = reader.GetInt64(5),
                SkippedBytes = reader.GetInt64(6),
                Succeeded = reader.GetInt32(7),
                Failed = reader.GetInt32(8),
                Skipped = reader.GetInt32(9),
                Mode = (CleanupMode)reader.GetInt32(10),
                IsCancelled = reader.GetInt32(11) != 0,
                Trigger = reader.GetString(12),
                CategorySummary = reader.GetString(13),
            });
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CleanupStatRow>> GetCategoryStatsAsync(CancellationToken cancellationToken = default)
    {
        var results = new List<CleanupStatRow>();
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT o.CategoryId, SUM(o.SizeBytes) AS Recovered, COUNT(*) AS Ops, MAX(s.CompletedUtc) AS LastOp
            FROM CleanupOperations o
            JOIN CleanupSessions s ON s.SessionId = o.SessionId
            WHERE o.Outcome IN (0, 1)
            GROUP BY o.CategoryId
            ORDER BY Recovered DESC;
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new CleanupStatRow
            {
                CategoryId = reader.GetString(0),
                RecoveredBytes = reader.IsDBNull(1) ? 0 : reader.GetInt64(1),
                Operations = reader.IsDBNull(2) ? 0 : Convert.ToInt32(reader.GetValue(2), CultureInfo.InvariantCulture),
                LastOperationUtc = reader.IsDBNull(3) ? DateTime.MinValue : SqliteDatabase.FromDb(reader.GetValue(3)),
            });
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<DateTime?> GetLastCleanupUtcAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT MAX(CompletedUtc) FROM CleanupSessions;";
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value is null or DBNull ? null : SqliteDatabase.FromDb(value);
    }

    /// <inheritdoc />
    public async Task<long> GetLifetimeRecoveredBytesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE(SUM(RecoveredBytes), 0) FROM CleanupSessions WHERE IsCancelled = 0;";
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value is null or DBNull ? 0 : Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }
}
