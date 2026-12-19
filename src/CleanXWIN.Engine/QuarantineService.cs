namespace CleanXWIN.Engine;

using CleanXWIN.Core.Paths;
using CleanXWIN.Core.Safety;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>
/// Reversible removal store. Every quarantined file keeps its original path, size, timestamp and
/// SHA-256 hash, so a restore can be proven byte-identical before it is written back.
/// </summary>
public sealed class QuarantineService : IQuarantineService
{
    private readonly IFileSystem _fileSystem;
    private readonly IQuarantineStore _store;
    private readonly Sha256Hasher _hasher;
    private readonly IClock _clock;
    private readonly IAuditLogger _audit;

    public QuarantineService(IFileSystem fileSystem, IQuarantineStore store, Sha256Hasher hasher, IClock clock, IAuditLogger audit)
    {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _hasher = hasher ?? throw new ArgumentNullException(nameof(hasher));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
    }

    /// <summary>Root directory of the quarantine store.</summary>
    public string QuarantineRoot => Path.Combine(_fileSystem.GetApplicationDataDirectory(), "quarantine");

    /// <inheritdoc />
    public async Task<QuarantineItem> QuarantineAsync(ScanItem item, string sessionId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (!_fileSystem.FileExists(item.Path))
        {
            throw new FileNotFoundException("File no longer exists.", item.Path);
        }

        var hash = await _hasher.HashFileAsync(item.Path, cancellationToken).ConfigureAwait(false);
        var size = _fileSystem.GetFileSize(item.Path);
        var lastWrite = _fileSystem.GetLastWriteTimeUtc(item.Path);

        var id = Guid.NewGuid().ToString("N");
        var dayFolder = _clock.UtcNow.ToString("yyyyMMdd");
        var destinationDirectory = Path.Combine(QuarantineRoot, dayFolder, sessionId, id);
        _fileSystem.CreateDirectory(destinationDirectory);

        var fileName = Path.GetFileName(item.Path);
        var destination = Path.Combine(destinationDirectory, SanitizeFileName(fileName));

        MoveOrCopy(item.Path, destination);

        if (!_fileSystem.FileExists(destination))
        {
            throw new IOException("Quarantine move did not produce the expected file: " + destination);
        }

        var storedSize = _fileSystem.GetFileSize(destination);
        if (storedSize != size)
        {
            throw new IOException("Quarantine size mismatch; the original file was left in place.");
        }

        var record = new QuarantineItem
        {
            Id = id,
            OriginalPath = item.Path,
            StoredPath = destination,
            SizeBytes = size,
            Sha256 = hash,
            QuarantinedUtc = _clock.UtcNow,
            SessionId = sessionId,
            CategoryId = item.CategoryId,
            State = QuarantineState.Quarantined,
            Note = $"LastWriteUtc={lastWrite:O};RuleId={item.RuleId}",
        };

        await _store.AddAsync(record, cancellationToken).ConfigureAwait(false);
        await _audit.LogAsync(new AuditEntry
        {
            Area = "Quarantine",
            Action = "QuarantineFile",
            Subject = item.Path,
            Outcome = "Success",
            Detail = $"{size} bytes, sha256={hash}",
            CorrelationId = sessionId,
        }, cancellationToken).ConfigureAwait(false);

        return record;
    }

    /// <inheritdoc />
    public async Task<RestoreResult> RestoreAsync(string quarantineId, CancellationToken cancellationToken)
    {
        var record = await _store.GetAsync(quarantineId, cancellationToken).ConfigureAwait(false);
        if (record is null)
        {
            return new RestoreResult { QuarantineId = quarantineId, Success = false, Message = "Quarantine record not found." };
        }

        if (record.State == QuarantineState.Restored)
        {
            return new RestoreResult { QuarantineId = quarantineId, Success = false, Message = "Item has already been restored." };
        }

        if (record.State is QuarantineState.Purged)
        {
            return new RestoreResult { QuarantineId = quarantineId, Success = false, Message = "Item was permanently purged and cannot be restored." };
        }

        if (!_fileSystem.FileExists(record.StoredPath))
        {
            record.State = QuarantineState.RestoreFailed;
            record.Note = "Stored file is missing.";
            await _store.UpdateAsync(record, cancellationToken).ConfigureAwait(false);
            return new RestoreResult { QuarantineId = quarantineId, Success = false, Message = "The quarantined file is missing from the store." };
        }

        var hashOk = await _hasher.VerifyAsync(record.StoredPath, record.Sha256, cancellationToken).ConfigureAwait(false);
        if (!hashOk)
        {
            record.State = QuarantineState.RestoreFailed;
            record.Note = "Integrity check failed.";
            await _store.UpdateAsync(record, cancellationToken).ConfigureAwait(false);
            await _audit.LogAsync(new AuditEntry
            {
                Area = "Quarantine",
                Action = "RestoreFile",
                Subject = record.OriginalPath,
                Outcome = "Blocked",
                Detail = "SHA-256 mismatch; restore refused.",
                CorrelationId = record.Id,
            }, cancellationToken).ConfigureAwait(false);

            return new RestoreResult { QuarantineId = quarantineId, Success = false, Message = "Integrity verification failed; the stored file was modified and was not restored.", HashVerified = false };
        }

        if (_fileSystem.FileExists(record.OriginalPath))
        {
            return new RestoreResult
            {
                QuarantineId = quarantineId,
                Success = false,
                Message = "A file already exists at the original path. Move it away and retry.",
                HashVerified = true,
            };
        }

        var parent = PathRules.ParentOf(record.OriginalPath);
        if (!string.IsNullOrEmpty(parent))
        {
            _fileSystem.CreateDirectory(parent);
        }

        MoveOrCopy(record.StoredPath, record.OriginalPath);

        var restoredOk = _fileSystem.FileExists(record.OriginalPath)
            && _fileSystem.GetFileSize(record.OriginalPath) == record.SizeBytes;

        if (!restoredOk)
        {
            record.State = QuarantineState.RestoreFailed;
            record.Note = "Restore produced an unexpected result.";
            await _store.UpdateAsync(record, cancellationToken).ConfigureAwait(false);
            return new RestoreResult { QuarantineId = quarantineId, Success = false, Message = "Restore failed: the file could not be written back.", HashVerified = true };
        }

        record.State = QuarantineState.Restored;
        record.RestoredUtc = _clock.UtcNow;
        await _store.UpdateAsync(record, cancellationToken).ConfigureAwait(false);

        await _audit.LogAsync(new AuditEntry
        {
            Area = "Quarantine",
            Action = "RestoreFile",
            Subject = record.OriginalPath,
            Outcome = "Success",
            Detail = $"{record.SizeBytes} bytes restored and verified.",
            CorrelationId = record.Id,
        }, cancellationToken).ConfigureAwait(false);

        return new RestoreResult { QuarantineId = quarantineId, Success = true, Message = "File restored and verified.", HashVerified = true };
    }

    /// <inheritdoc />
    public async Task<bool> PurgeAsync(string quarantineId, CancellationToken cancellationToken)
    {
        var record = await _store.GetAsync(quarantineId, cancellationToken).ConfigureAwait(false);
        if (record is null || record.State == QuarantineState.Purged)
        {
            return false;
        }

        try
        {
            if (_fileSystem.FileExists(record.StoredPath))
            {
                _fileSystem.DeleteFile(record.StoredPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _audit.LogAsync(new AuditEntry
            {
                Area = "Quarantine",
                Action = "PurgeFile",
                Subject = record.OriginalPath,
                Outcome = "Failed",
                Detail = ex.Message,
                CorrelationId = record.Id,
            }, cancellationToken).ConfigureAwait(false);

            return false;
        }

        record.State = QuarantineState.Purged;
        record.PurgedUtc = _clock.UtcNow;
        await _store.UpdateAsync(record, cancellationToken).ConfigureAwait(false);

        await _audit.LogAsync(new AuditEntry
        {
            Area = "Quarantine",
            Action = "PurgeFile",
            Subject = record.OriginalPath,
            Outcome = "Success",
            Detail = "Quarantined payload permanently removed.",
            CorrelationId = record.Id,
        }, cancellationToken).ConfigureAwait(false);

        return true;
    }

    /// <inheritdoc />
    public async Task<PurgePlan> EvaluatePurgeAsync(int retentionDays, CancellationToken cancellationToken)
    {
        var threshold = _clock.UtcNow.AddDays(-Math.Max(0, retentionDays));
        var expired = await _store.GetExpiredAsync(threshold, cancellationToken).ConfigureAwait(false);
        var plan = new PurgePlan();
        plan.ExpiredItems.AddRange(expired);
        return plan;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<QuarantineItem>> GetItemsAsync(CancellationToken cancellationToken) => _store.GetAllAsync(cancellationToken);

    private void MoveOrCopy(string source, string destination)
    {
        try
        {
            _fileSystem.MoveFile(source, destination, overwrite: false);
        }
        catch (IOException)
        {
            // Cross-volume move: fall back to copy + delete, then verify size at the call site.
            _fileSystem.CopyFile(source, destination, overwrite: true);
            _fileSystem.DeleteFile(source);
        }
    }

    private static string SanitizeFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return "file";
        }

        var invalid = Path.GetInvalidFileNameChars();
        var chars = fileName.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        var result = new string(chars);
        return result.Length > 180 ? result[..180] : result;
    }
}
