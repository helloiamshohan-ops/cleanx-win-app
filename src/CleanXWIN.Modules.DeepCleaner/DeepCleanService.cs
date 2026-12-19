namespace CleanXWIN.Modules.DeepCleaner;

using System.Reflection;
using CleanXWIN.Core.Safety;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>
/// Deep analysis. Everything here is read-only discovery: nothing is deleted, nothing is
/// pre-selected, and duplicate detection always proves equality with SHA-256 before reporting.
/// </summary>
public sealed class DeepCleanService : IDeepCleanService
{
    private const int MaxResults = 500;
    private const int MaxHashCandidates = 4000;

    private static readonly string[] ExcludedDirectoryNames =
    {
        "$Recycle.Bin", "System Volume Information", "node_modules", ".git", "Windows", "WinSxS",
    };

    private readonly IFileSystem _fileSystem;
    private readonly Sha256Hasher _hasher;
    private readonly IApplicationInventoryService _inventory;
    private readonly IClock _clock;

    public DeepCleanService(IFileSystem fileSystem, Sha256Hasher hasher, IApplicationInventoryService inventory, IClock clock)
    {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _hasher = hasher ?? throw new ArgumentNullException(nameof(hasher));
        _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DiscoveredFile>> FindLargeFilesAsync(
        string root,
        long minimumBytes,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        var found = new List<DiscoveredFile>();
        var scanned = 0;

        foreach (var file in _fileSystem.EnumerateFiles(root, true, ExcludedDirectoryNames, null, cancellationToken))
        {
            scanned++;
            long size;
            try
            {
                size = _fileSystem.GetFileSize(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            if (size < Math.Max(1, minimumBytes))
            {
                continue;
            }

            found.Add(new DiscoveredFile
            {
                Path = file,
                SizeBytes = size,
                LastWriteUtc = SafeLastWrite(file),
                Detail = "Large file",
            });

            if (scanned % 200 == 0)
            {
                progress?.Report(new ScanProgress("large-files", file, scanned, found.Sum(f => f.SizeBytes), null));
            }
        }

        return Task.FromResult<IReadOnlyList<DiscoveredFile>>(
            found.OrderByDescending(f => f.SizeBytes).Take(MaxResults).ToList());
    }

    /// <inheritdoc />
    public async Task<DuplicateAnalysisResult> FindDuplicatesAsync(
        string root,
        long minimumBytes,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        var result = new DuplicateAnalysisResult();
        var bySize = new Dictionary<long, List<string>>();
        var inspected = 0;

        foreach (var file in _fileSystem.EnumerateFiles(root, true, ExcludedDirectoryNames, null, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            inspected++;

            long size;
            try
            {
                size = _fileSystem.GetFileSize(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            if (size < Math.Max(1, minimumBytes))
            {
                continue;
            }

            if (!bySize.TryGetValue(size, out var list))
            {
                list = new List<string>();
                bySize[size] = list;
            }

            list.Add(file);
            result.FilesInspected = inspected;

            if (inspected % 250 == 0)
            {
                progress?.Report(new ScanProgress("duplicates", file, inspected, 0, null));
            }
        }

        var hashed = 0;
        foreach (var (size, files) in bySize.Where(pair => pair.Value.Count > 1).OrderByDescending(pair => pair.Key))
        {
            if (hashed >= MaxHashCandidates)
            {
                break;
            }

            var byHash = new Dictionary<string, List<DiscoveredFile>>(StringComparer.OrdinalIgnoreCase);

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (hashed++ >= MaxHashCandidates)
                {
                    break;
                }

                string hash;
                try
                {
                    hash = await _hasher.HashFileAsync(file, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                if (!byHash.TryGetValue(hash, out var group))
                {
                    group = new List<DiscoveredFile>();
                    byHash[hash] = group;
                }

                group.Add(new DiscoveredFile
                {
                    Path = file,
                    SizeBytes = size,
                    LastWriteUtc = SafeLastWrite(file),
                    Detail = "Identical content",
                });

                progress?.Report(new ScanProgress("duplicates", file, hashed, 0, null));
            }

            foreach (var (hash, group) in byHash.Where(pair => pair.Value.Count > 1))
            {
                var duplicate = new DuplicateGroup { Hash = hash, SizeBytes = size };
                duplicate.Files.AddRange(group);
                result.Groups.Add(duplicate);
            }
        }

        return result;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> FindEmptyFoldersAsync(
        string root,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        var empty = new List<string>();
        var scanned = 0;

        foreach (var directory in _fileSystem.EnumerateDirectories(root, true, ExcludedDirectoryNames, null, cancellationToken))
        {
            scanned++;
            try
            {
                if (Directory.EnumerateFileSystemEntries(directory).Any())
                {
                    continue;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            empty.Add(directory);

            if (scanned % 200 == 0)
            {
                progress?.Report(new ScanProgress("empty-folders", directory, scanned, 0, null));
            }
        }

        return Task.FromResult<IReadOnlyList<string>>(empty.Take(MaxResults).ToList());
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DiscoveredFile>> FindOldFilesAsync(
        string root,
        int olderThanDays,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        var threshold = _clock.UtcNow.AddDays(-Math.Max(1, olderThanDays));
        var found = new List<DiscoveredFile>();
        var scanned = 0;

        foreach (var file in _fileSystem.EnumerateFiles(root, true, ExcludedDirectoryNames, null, cancellationToken))
        {
            scanned++;
            DateTime lastWrite;
            long size;

            try
            {
                lastWrite = _fileSystem.GetLastWriteTimeUtc(file);
                size = _fileSystem.GetFileSize(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            if (lastWrite > threshold)
            {
                continue;
            }

            found.Add(new DiscoveredFile
            {
                Path = file,
                SizeBytes = size,
                LastWriteUtc = lastWrite,
                Detail = $"Not modified since {lastWrite:yyyy-MM-dd}",
            });

            if (scanned % 200 == 0)
            {
                progress?.Report(new ScanProgress("old-files", file, scanned, found.Sum(f => f.SizeBytes), null));
            }
        }

        return Task.FromResult<IReadOnlyList<DiscoveredFile>>(
            found.OrderByDescending(f => f.SizeBytes).Take(MaxResults).ToList());
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DiscoveredFile>> FindBrokenShortcutsAsync(string root, CancellationToken cancellationToken)
    {
        var broken = new List<DiscoveredFile>();

        foreach (var file in _fileSystem.EnumerateFiles(root, true, ExcludedDirectoryNames, null, cancellationToken))
        {
            if (!string.Equals(Path.GetExtension(file), ".lnk", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var target = TryResolveShortcutTarget(file);
            if (target is null)
            {
                // Unresolvable shortcuts are reported without a claim about why.
                broken.Add(new DiscoveredFile
                {
                    Path = file,
                    SizeBytes = SafeSize(file),
                    LastWriteUtc = SafeLastWrite(file),
                    Detail = "Shortcut target could not be resolved (the link is broken or access was denied).",
                });
                continue;
            }

            if (!_fileSystem.FileExists(target) && !_fileSystem.DirectoryExists(target))
            {
                broken.Add(new DiscoveredFile
                {
                    Path = file,
                    SizeBytes = SafeSize(file),
                    LastWriteUtc = SafeLastWrite(file),
                    Detail = "Target no longer exists: " + target,
                });
            }

            if (broken.Count >= MaxResults)
            {
                break;
            }
        }

        return Task.FromResult<IReadOnlyList<DiscoveredFile>>(broken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DiscoveredFile>> FindInstallerFilesAsync(
        string root,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        var found = new List<DiscoveredFile>();
        var threshold = _clock.UtcNow.AddDays(-30);

        foreach (var file in _fileSystem.EnumerateFiles(root, true, ExcludedDirectoryNames, null, cancellationToken))
        {
            var extension = Path.GetExtension(file);
            if (!extension.Equals(".msi", StringComparison.OrdinalIgnoreCase)
                && !extension.Equals(".msp", StringComparison.OrdinalIgnoreCase)
                && !extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var name = Path.GetFileName(file);
            var looksLikeInstaller = name.Contains("setup", StringComparison.OrdinalIgnoreCase)
                || name.Contains("install", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".msi", StringComparison.OrdinalIgnoreCase);

            if (!looksLikeInstaller)
            {
                continue;
            }

            DateTime lastWrite;
            try
            {
                lastWrite = _fileSystem.GetLastWriteTimeUtc(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            if (lastWrite > threshold)
            {
                continue;
            }

            found.Add(new DiscoveredFile
            {
                Path = file,
                SizeBytes = SafeSize(file),
                LastWriteUtc = lastWrite,
                Detail = "Old installer package",
            });

            progress?.Report(new ScanProgress("installers", file, found.Count, found.Sum(f => f.SizeBytes), null));
        }

        return Task.FromResult<IReadOnlyList<DiscoveredFile>>(
            found.OrderByDescending(f => f.SizeBytes).Take(MaxResults).ToList());
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DiscoveredFile>> FindLeftoverApplicationFilesAsync(CancellationToken cancellationToken)
    {
        var applications = await _inventory.GetInstalledApplicationsAsync(cancellationToken).ConfigureAwait(false);
        var knownNames = applications
            .Select(a => a.DisplayName.ToLowerInvariant())
            .Where(n => n.Length >= 3)
            .ToList();

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData) || !_fileSystem.DirectoryExists(localAppData))
        {
            return Array.Empty<DiscoveredFile>();
        }

        var results = new List<DiscoveredFile>();

        foreach (var directory in _fileSystem.EnumerateDirectories(localAppData, false, null, null, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var leaf = Path.GetFileName(directory);

            if (leaf.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase)
                || leaf.StartsWith("Google", StringComparison.OrdinalIgnoreCase)
                || leaf.StartsWith("Mozilla", StringComparison.OrdinalIgnoreCase)
                || leaf.Equals("Temp", StringComparison.OrdinalIgnoreCase)
                || leaf.Equals("Packages", StringComparison.OrdinalIgnoreCase)
                || leaf.Equals("Programs", StringComparison.OrdinalIgnoreCase)
                || leaf.Equals("CleanXWIN", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var normalized = leaf.ToLowerInvariant();
            var matchesInstalled = knownNames.Any(name => name.Contains(normalized, StringComparison.Ordinal) || normalized.Contains(name, StringComparison.Ordinal));

            if (matchesInstalled)
            {
                continue;
            }

            results.Add(new DiscoveredFile
            {
                Path = directory,
                SizeBytes = DirectorySize(directory, cancellationToken),
                LastWriteUtc = SafeLastWrite(directory),
                Detail = "No installed application name matches this folder. Review before removing anything.",
            });

            if (results.Count >= 100)
            {
                break;
            }
        }

        return results;
    }

    private long DirectorySize(string directory, CancellationToken cancellationToken)
    {
        long total = 0;
        foreach (var file in _fileSystem.EnumerateFiles(directory, true, null, null, cancellationToken))
        {
            total += SafeSize(file);
        }

        return total;
    }

    private long SafeSize(string path)
    {
        try
        {
            return _fileSystem.GetFileSize(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private DateTime SafeLastWrite(string path)
    {
        try
        {
            return _fileSystem.GetLastWriteTimeUtc(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return DateTime.MinValue;
        }
    }

    /// <summary>
    /// Resolves a .lnk target through the shell's WScript.Shell COM object using late binding, so the
    /// application needs no COM interop assembly. Returns null when it cannot be resolved.
    /// </summary>
    private static string? TryResolveShortcutTarget(string shortcutPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        object? shell = null;
        object? shortcut = null;
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
            {
                return null;
            }

            shell = Activator.CreateInstance(shellType);
            if (shell is null)
            {
                return null;
            }

            shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath });
            if (shortcut is null)
            {
                return null;
            }

            var target = shortcut.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, shortcut, null) as string;
            return string.IsNullOrWhiteSpace(target) ? null : target;
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            if (shortcut is not null && System.Runtime.InteropServices.Marshal.IsComObject(shortcut))
            {
                System.Runtime.InteropServices.Marshal.ReleaseComObject(shortcut);
            }

            if (shell is not null && System.Runtime.InteropServices.Marshal.IsComObject(shell))
            {
                System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
            }
        }
    }
}
