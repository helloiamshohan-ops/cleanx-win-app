namespace CleanXWIN.Data;

using System.Globalization;
using Microsoft.Data.Sqlite;

/// <summary>
/// Owns the SQLite connection string, applies versioned schema migrations (PRAGMA user_version),
/// and exposes small helpers used by the stores. The database is local-only and never leaves the
/// machine.
/// </summary>
public sealed class SqliteDatabase
{
    public const int CurrentSchemaVersion = 1;

    private readonly SemaphoreSlim _migrationGate = new(1, 1);
    private readonly string _connectionString;
    private bool _initialised;

    public SqliteDatabase(string databasePath)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
        {
            throw new ArgumentException("Database path is required.", nameof(databasePath));
        }

        DatabasePath = databasePath;
        var directory = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            Pooling = true,
        }.ToString();
    }

    /// <summary>Absolute path of the database file.</summary>
    public string DatabasePath { get; }

    /// <summary>Opens a ready-to-use connection, running migrations on first use.</summary>
    public async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken = default)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        await using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON; PRAGMA synchronous=NORMAL;";
            await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        if (!_initialised)
        {
            await MigrateAsync().ConfigureAwait(false);
        }

        return connection;
    }

    /// <summary>Applies pending schema migrations. Safe to call concurrently.</summary>
    public async Task MigrateAsync(CancellationToken cancellationToken = default)
    {
        await _migrationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialised)
            {
                return;
            }

            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

            var version = await GetUserVersionAsync(connection, cancellationToken).ConfigureAwait(false);

            if (version < 1)
            {
                await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                await using (var command = connection.CreateCommand())
                {
                    command.Transaction = (SqliteTransaction)transaction;
                    command.CommandText = SchemaV1;
                    await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                await using (var setVersion = connection.CreateCommand())
                {
                    setVersion.Transaction = (SqliteTransaction)transaction;
                    setVersion.CommandText = $"PRAGMA user_version = {CurrentSchemaVersion};";
                    await setVersion.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            _initialised = true;
        }
        finally
        {
            _migrationGate.Release();
        }
    }

    /// <summary>Schema version stored in the file (used by tests and diagnostics).</summary>
    public async Task<int> ReadSchemaVersionAsync(CancellationToken cancellationToken = default)
    {
        await MigrateAsync(cancellationToken).ConfigureAwait(false);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return await GetUserVersionAsync(connection, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Runs <c>PRAGMA integrity_check</c>.</summary>
    public async Task<bool> CheckIntegrityAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await MigrateAsync(cancellationToken).ConfigureAwait(false);

            await using var connection = new SqliteConnection(_connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA integrity_check;";
            var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return string.Equals(result?.ToString(), "ok", StringComparison.OrdinalIgnoreCase);
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    /// <summary>Creates a consistent snapshot of the database using <c>VACUUM INTO</c>.</summary>
    public async Task<string> BackupToAsync(string directory, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(directory);
        var target = Path.Combine(directory, $"cleanxwin-{DateTime.UtcNow:yyyyMMdd-HHmmss}.db");

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        if (File.Exists(target))
        {
            File.Delete(target);
        }

        await using var command = connection.CreateCommand();
        command.CommandText = "VACUUM INTO $target;";
        command.Parameters.AddWithValue("$target", target);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        return target;
    }

    /// <summary>Format helper for round-trip timestamps.</summary>
    public static string ToDb(DateTime value) => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    /// <summary>Parses a round-trip timestamp; returns <see cref="DateTime.MinValue"/> on bad data.</summary>
    public static DateTime FromDb(object? value)
    {
        if (value is null || value is DBNull)
        {
            return DateTime.MinValue;
        }

        var text = value.ToString();
        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
            ? parsed
            : DateTime.MinValue;
    }

    /// <summary>Adds a nullable parameter without leaking DBNull handling into callers.</summary>
    public static void AddNullable(SqliteCommand command, string name, object? value) =>
        command.Parameters.AddWithValue(name, value ?? DBNull.Value);

    private static async Task<int> GetUserVersionAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result is null or DBNull ? 0 : Convert.ToInt32(result, CultureInfo.InvariantCulture);
    }

    private const string SchemaV1 = """
        CREATE TABLE IF NOT EXISTS AppSettings (
            Key TEXT PRIMARY KEY,
            Value TEXT NOT NULL,
            UpdatedUtc TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS CleanerCategories (
            Id TEXT PRIMARY KEY,
            Title TEXT NOT NULL,
            Description TEXT NOT NULL,
            SafetyLevel INTEGER NOT NULL,
            IsEnabled INTEGER NOT NULL
        );

        CREATE TABLE IF NOT EXISTS CleanerRules (
            Id TEXT PRIMARY KEY,
            CategoryId TEXT NOT NULL,
            Name TEXT NOT NULL,
            SafetyLevel INTEGER NOT NULL,
            IsEnabled INTEGER NOT NULL
        );

        CREATE TABLE IF NOT EXISTS ScanSessions (
            SessionId TEXT PRIMARY KEY,
            StartedUtc TEXT NOT NULL,
            CompletedUtc TEXT NOT NULL,
            TotalBytes INTEGER NOT NULL,
            TotalFiles INTEGER NOT NULL,
            TotalSkipped INTEGER NOT NULL,
            ErrorCount INTEGER NOT NULL,
            IsCancelled INTEGER NOT NULL,
            Trigger TEXT NOT NULL,
            CategorySummary TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS ScanItems (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            SessionId TEXT NOT NULL,
            Path TEXT NOT NULL,
            SizeBytes INTEGER NOT NULL,
            CategoryId TEXT NOT NULL,
            RuleId TEXT NOT NULL,
            SafetyLevel INTEGER NOT NULL,
            IsEligible INTEGER NOT NULL,
            SkipReason INTEGER NOT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_ScanItems_Session ON ScanItems (SessionId);

        CREATE TABLE IF NOT EXISTS CleanupSessions (
            SessionId TEXT PRIMARY KEY,
            ScanSessionId TEXT NOT NULL,
            StartedUtc TEXT NOT NULL,
            CompletedUtc TEXT NOT NULL,
            RecoveredBytes INTEGER NOT NULL,
            FailedBytes INTEGER NOT NULL,
            SkippedBytes INTEGER NOT NULL,
            Succeeded INTEGER NOT NULL,
            Failed INTEGER NOT NULL,
            Skipped INTEGER NOT NULL,
            Mode INTEGER NOT NULL,
            IsCancelled INTEGER NOT NULL,
            Trigger TEXT NOT NULL,
            CategorySummary TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS CleanupOperations (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            SessionId TEXT NOT NULL,
            Path TEXT NOT NULL,
            SizeBytes INTEGER NOT NULL,
            CategoryId TEXT NOT NULL,
            Outcome INTEGER NOT NULL,
            Message TEXT NULL,
            QuarantineId TEXT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_CleanupOperations_Session ON CleanupOperations (SessionId);
        CREATE INDEX IF NOT EXISTS IX_CleanupOperations_Category ON CleanupOperations (CategoryId);

        CREATE TABLE IF NOT EXISTS BackupRecords (
            Id TEXT PRIMARY KEY,
            KeyPath TEXT NOT NULL,
            FilePath TEXT NOT NULL,
            SizeBytes INTEGER NOT NULL,
            Sha256 TEXT NOT NULL,
            CreatedUtc TEXT NOT NULL,
            Verified INTEGER NOT NULL
        );

        CREATE TABLE IF NOT EXISTS QuarantineItems (
            Id TEXT PRIMARY KEY,
            OriginalPath TEXT NOT NULL,
            StoredPath TEXT NOT NULL,
            SizeBytes INTEGER NOT NULL,
            Sha256 TEXT NOT NULL,
            QuarantinedUtc TEXT NOT NULL,
            RestoredUtc TEXT NULL,
            PurgedUtc TEXT NULL,
            State INTEGER NOT NULL,
            SessionId TEXT NOT NULL,
            CategoryId TEXT NOT NULL,
            Note TEXT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_QuarantineItems_State ON QuarantineItems (State);

        CREATE TABLE IF NOT EXISTS Whitelist (
            Path TEXT PRIMARY KEY,
            AddedUtc TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS IgnoreList (
            CategoryId TEXT PRIMARY KEY,
            AddedUtc TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS ScheduledJobs (
            Id TEXT PRIMARY KEY,
            Json TEXT NOT NULL,
            State INTEGER NOT NULL,
            UpdatedUtc TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS ApplicationInventory (
            Id TEXT PRIMARY KEY,
            DisplayName TEXT NOT NULL,
            Publisher TEXT NULL,
            Version TEXT NULL,
            Source TEXT NOT NULL,
            Json TEXT NOT NULL,
            CapturedUtc TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS AuditLogs (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            TimestampUtc TEXT NOT NULL,
            Area TEXT NOT NULL,
            Action TEXT NOT NULL,
            Subject TEXT NULL,
            Outcome TEXT NOT NULL,
            Detail TEXT NULL,
            CorrelationId TEXT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_AuditLogs_Timestamp ON AuditLogs (TimestampUtc);

        CREATE TABLE IF NOT EXISTS ReportHistory (
            Id TEXT PRIMARY KEY,
            Kind TEXT NOT NULL,
            Title TEXT NOT NULL,
            FilePath TEXT NOT NULL,
            Format TEXT NOT NULL,
            SizeBytes INTEGER NOT NULL,
            CreatedUtc TEXT NOT NULL
        );
        """;
}
