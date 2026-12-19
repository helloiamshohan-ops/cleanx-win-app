namespace CleanXWIN.Windows;

using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using CleanXWIN.Core.Safety;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>
/// Registry backups produced with <c>reg.exe export</c>, hashed with SHA-256 and re-verified before
/// any restore. The index lives in the application data folder as JSON so a backup can be restored
/// even if the SQLite database is unavailable.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class RegistryBackupService : IRegistryBackupService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IPlatformInfo _platform;
    private readonly IProcessRunner _processRunner;
    private readonly IFileSystem _fileSystem;
    private readonly Sha256Hasher _hasher;
    private readonly IClock _clock;

    public RegistryBackupService(
        IPlatformInfo platform,
        IProcessRunner processRunner,
        IFileSystem fileSystem,
        Sha256Hasher hasher,
        IClock clock)
    {
        _platform = platform ?? throw new ArgumentNullException(nameof(platform));
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _hasher = hasher ?? throw new ArgumentNullException(nameof(hasher));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    private string BackupDirectory => Path.Combine(_platform.AppDataDirectory, "registry-backups");
    private string IndexPath => Path.Combine(BackupDirectory, "index.json");

    /// <inheritdoc />
    public async Task<RegistryBackupRecord> BackupKeyAsync(string keyPath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(keyPath))
        {
            throw new ArgumentException("A registry key path is required.", nameof(keyPath));
        }

        Directory.CreateDirectory(BackupDirectory);

        var id = Guid.NewGuid().ToString("N");
        var filePath = Path.Combine(BackupDirectory, $"{id}.reg");

        var result = await _processRunner.RunAsync(new ProcessRunRequest
        {
            FileName = Path.Combine(Environment.SystemDirectory, "reg.exe"),
            Arguments = $"export \"{keyPath}\" \"{filePath}\" /y",
            TimeoutSeconds = 60,
        }, cancellationToken).ConfigureAwait(false);

        if (result.ExitCode != 0 || !_fileSystem.FileExists(filePath))
        {
            throw new InvalidOperationException($"reg.exe export failed for '{keyPath}': {result.CombinedOutput.Trim()}");
        }

        var size = _fileSystem.GetFileSize(filePath);
        var hash = await _hasher.HashFileAsync(filePath, cancellationToken).ConfigureAwait(false);
        var verified = await VerifyFileAsync(filePath, hash, cancellationToken).ConfigureAwait(false);

        var record = new RegistryBackupRecord
        {
            Id = id,
            KeyPath = keyPath,
            FilePath = filePath,
            SizeBytes = size,
            Sha256 = hash,
            CreatedUtc = _clock.UtcNow,
            Verified = verified,
            VerificationMessage = verified
                ? "Header and SHA-256 verified."
                : "Backup created but verification failed.",
        };

        await AddToIndexAsync(record, cancellationToken).ConfigureAwait(false);
        return record;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RegistryBackupRecord>> ListAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return ReadIndex();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<bool> RestoreAsync(string backupId, bool userConfirmed, CancellationToken cancellationToken = default)
    {
        if (!userConfirmed)
        {
            throw new InvalidOperationException("Restoring a registry backup requires explicit confirmation.");
        }

        var record = (await ListAsync(cancellationToken).ConfigureAwait(false)).FirstOrDefault(r => r.Id == backupId);
        if (record is null || !_fileSystem.FileExists(record.FilePath))
        {
            return false;
        }

        // Integrity must be re-proven immediately before the import.
        var valid = await VerifyFileAsync(record.FilePath, record.Sha256, cancellationToken).ConfigureAwait(false);
        if (!valid)
        {
            return false;
        }

        var regPath = Path.Combine(Environment.SystemDirectory, "reg.exe");
        var isMachineKey = record.KeyPath.StartsWith("HKLM", StringComparison.OrdinalIgnoreCase)
            || record.KeyPath.StartsWith("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase);

        if (isMachineKey && !_platform.IsElevated)
        {
            var started = _processRunner.LaunchElevated(regPath, $"import \"{record.FilePath}\"", out _);
            return started;
        }

        var result = await _processRunner.RunAsync(new ProcessRunRequest
        {
            FileName = regPath,
            Arguments = $"import \"{record.FilePath}\"",
            TimeoutSeconds = 120,
        }, cancellationToken).ConfigureAwait(false);

        return result.ExitCode == 0;
    }

    private async Task<bool> VerifyFileAsync(string path, string expectedHash, CancellationToken cancellationToken)
    {
        try
        {
            using var stream = _fileSystem.OpenRead(path);
            using var reader = new StreamReader(stream, detectEncodingFromByteOrderMarks: true);
            var header = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);

            var headerOk = header is not null
                && header.Contains("Windows Registry Editor", StringComparison.OrdinalIgnoreCase);

            if (!headerOk)
            {
                return false;
            }

            return await _hasher.VerifyAsync(path, expectedHash, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private async Task AddToIndexAsync(RegistryBackupRecord record, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var index = ReadIndex();
            index.Add(record);
            await File.WriteAllTextAsync(IndexPath, JsonSerializer.Serialize(index, JsonOptions), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private List<RegistryBackupRecord> ReadIndex()
    {
        try
        {
            if (!File.Exists(IndexPath))
            {
                return new List<RegistryBackupRecord>();
            }

            var json = File.ReadAllText(IndexPath);
            return JsonSerializer.Deserialize<List<RegistryBackupRecord>>(json, JsonOptions) ?? new List<RegistryBackupRecord>();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new List<RegistryBackupRecord>();
        }
    }
}

/// <summary>Startup toggle backups (so a disabled startup entry can always be re-enabled).</summary>
[SupportedOSPlatform("windows")]
public sealed class StartupBackupStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly IPlatformInfo _platform;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public StartupBackupStore(IPlatformInfo platform)
    {
        _platform = platform ?? throw new ArgumentNullException(nameof(platform));
    }

    private string FilePath => Path.Combine(_platform.AppDataDirectory, "startup-backups.json");

    /// <summary>A disabled startup entry that can be restored.</summary>
    public sealed class Entry
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = string.Empty;
        public string RegistryHive { get; set; } = "HKCU";
        public string SubKey { get; set; } = string.Empty;
        public string ValueName { get; set; } = string.Empty;
        public string Command { get; set; } = string.Empty;
        public string? OriginalFilePath { get; set; }
        public DateTime DisabledUtc { get; set; } = DateTime.UtcNow;
    }

    /// <summary>Records a disabled registry value.</summary>
    public async Task RememberRegistryValueAsync(Entry entry, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var all = Read();
            all.RemoveAll(e => e.RegistryHive == entry.RegistryHive
                && e.SubKey == entry.SubKey
                && e.ValueName == entry.ValueName);
            all.Add(entry);
            Write(all);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Records a disabled startup-folder shortcut.</summary>
    public async Task RememberFileAsync(Entry entry, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var all = Read();
            all.RemoveAll(e => e.OriginalFilePath is not null
                && string.Equals(e.OriginalFilePath, entry.OriginalFilePath, StringComparison.OrdinalIgnoreCase));
            all.Add(entry);
            Write(all);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Removes a record once the entry has been re-enabled.</summary>
    public async Task ForgetAsync(string id, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var all = Read();
            all.RemoveAll(e => e.Id == id);
            Write(all);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>All remembered entries.</summary>
    public async Task<IReadOnlyList<Entry>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return Read();
        }
        finally
        {
            _gate.Release();
        }
    }

    private List<Entry> Read()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return new List<Entry>();
            }

            return JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(FilePath), JsonOptions) ?? new List<Entry>();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new List<Entry>();
        }
    }

    private void Write(List<Entry> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath) ?? _platform.AppDataDirectory);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(entries, JsonOptions));
    }
}
