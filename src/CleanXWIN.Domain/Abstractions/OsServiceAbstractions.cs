namespace CleanXWIN.Domain.Abstractions;

using CleanXWIN.Domain.Models;

/// <summary>Recycle bin state measured through the documented shell API.</summary>
public sealed class RecycleBinInfo
{
    public long Bytes { get; init; }
    public int ItemCount { get; init; }
    public bool Available { get; init; } = true;
}

/// <summary>Shell recycle bin access. Uses SHQueryRecycleBin / SHEmptyRecycleBin.</summary>
public interface IRecycleBinService
{
    Task<RecycleBinInfo> QueryAsync(CancellationToken cancellationToken = default);

    /// <summary>Empties the bin for all ready fixed drives. Requires explicit confirmation.</summary>
    Task<bool> EmptyAsync(bool userConfirmed, CancellationToken cancellationToken = default);
}

/// <summary>Clipboard access used by the privacy module.</summary>
public interface IClipboardService
{
    /// <summary>Clears the clipboard. Returns false when another process holds the clipboard open.</summary>
    bool Clear();
}

/// <summary>Registry backup and restore using the documented <c>reg.exe export</c> mechanism.</summary>
public interface IRegistryBackupService
{
    Task<RegistryBackupRecord> BackupKeyAsync(string keyPath, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RegistryBackupRecord>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>Re-imports a backup after re-verifying its SHA-256 hash. Requires explicit confirmation.</summary>
    Task<bool> RestoreAsync(string backupId, bool userConfirmed, CancellationToken cancellationToken = default);
}
