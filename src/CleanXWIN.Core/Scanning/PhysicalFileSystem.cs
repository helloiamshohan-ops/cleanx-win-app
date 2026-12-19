namespace CleanXWIN.Core.Scanning;

using CleanXWIN.Core.Paths;
using CleanXWIN.Domain.Abstractions;

/// <summary>
/// Real file-system implementation. Traversal is manual (not <see cref="EnumerationOptions"/>)
/// so that excluded directory names are honoured, reparse points are never entered, and every
/// inaccessible entry is reported instead of silently swallowed.
/// </summary>
public sealed class PhysicalFileSystem : IFileSystem
{
    private readonly IPlatformInfo _platform;

    public PhysicalFileSystem(IPlatformInfo platform)
    {
        _platform = platform ?? throw new ArgumentNullException(nameof(platform));
    }

    /// <inheritdoc />
    public bool FileExists(string path)
    {
        try
        {
            return File.Exists(path);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public bool DirectoryExists(string path)
    {
        try
        {
            return Directory.Exists(path);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public IEnumerable<string> EnumerateFiles(
        string root,
        bool recurse,
        IReadOnlyCollection<string>? excludedDirectoryNames = null,
        Action<string, Exception>? onError = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(root) || !DirectoryExists(root))
        {
            yield break;
        }

        var excluded = excludedDirectoryNames is { Count: > 0 }
            ? new HashSet<string>(excludedDirectoryNames, StringComparer.OrdinalIgnoreCase)
            : null;

        var pending = new Stack<string>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = pending.Pop();

            string[] files;
            try
            {
                files = Directory.GetFiles(directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                onError?.Invoke(directory, ex);
                continue;
            }

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (IsReparsePoint(file))
                {
                    continue;
                }

                yield return file;
            }

            if (!recurse)
            {
                continue;
            }

            string[] subdirectories;
            try
            {
                subdirectories = Directory.GetDirectories(directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                onError?.Invoke(directory, ex);
                continue;
            }

            foreach (var subdirectory in subdirectories)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var leaf = Path.GetFileName(subdirectory);
                if (excluded is not null && excluded.Contains(leaf))
                {
                    continue;
                }

                if (IsReparsePoint(subdirectory))
                {
                    continue;
                }

                pending.Push(subdirectory);
            }
        }
    }

    /// <inheritdoc />
    public IEnumerable<string> EnumerateDirectories(
        string root,
        bool recurse,
        IReadOnlyCollection<string>? excludedDirectoryNames = null,
        Action<string, Exception>? onError = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(root) || !DirectoryExists(root))
        {
            yield break;
        }

        var excluded = excludedDirectoryNames is { Count: > 0 }
            ? new HashSet<string>(excludedDirectoryNames, StringComparer.OrdinalIgnoreCase)
            : null;

        var pending = new Stack<string>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = pending.Pop();

            string[] subdirectories;
            try
            {
                subdirectories = Directory.GetDirectories(directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                onError?.Invoke(directory, ex);
                continue;
            }

            foreach (var subdirectory in subdirectories)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (IsReparsePoint(subdirectory))
                {
                    continue;
                }

                var leaf = Path.GetFileName(subdirectory);
                if (excluded is not null && excluded.Contains(leaf))
                {
                    continue;
                }

                yield return subdirectory;

                if (recurse)
                {
                    pending.Push(subdirectory);
                }
            }
        }
    }

    /// <inheritdoc />
    public long GetFileSize(string path) => new FileInfo(path).Length;

    /// <inheritdoc />
    public DateTime GetLastWriteTimeUtc(string path) => File.GetLastWriteTimeUtc(path);

    /// <inheritdoc />
    public FileAttributes GetAttributes(string path) => File.GetAttributes(path);

    /// <inheritdoc />
    public bool IsReparsePoint(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            return (attributes & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Unknown state - treat as a reparse point so traversal refuses to continue.
            return true;
        }
    }

    /// <inheritdoc />
    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    /// <inheritdoc />
    public void MoveFile(string sourcePath, string destinationPath, bool overwrite) => File.Move(sourcePath, destinationPath, overwrite);

    /// <inheritdoc />
    public void CopyFile(string sourcePath, string destinationPath, bool overwrite) => File.Copy(sourcePath, destinationPath, overwrite);

    /// <inheritdoc />
    public void DeleteFile(string path) => File.Delete(path);

    /// <inheritdoc />
    public void DeleteDirectory(string path, bool recursive) => Directory.Delete(path, recursive);

    /// <inheritdoc />
    public Stream OpenRead(string path) => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 64 * 1024, FileOptions.SequentialScan);

    /// <inheritdoc />
    public Stream CreateFile(string path) => new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024);

    /// <inheritdoc />
    public string GetTempDirectory() => Path.GetTempPath();

    /// <inheritdoc />
    public string GetApplicationDataDirectory() => _platform.AppDataDirectory;

    /// <inheritdoc />
    public IReadOnlyList<string> GetLogicalDrives() => DriveInfo.GetDrives().Select(d => d.Name).ToList();

    /// <inheritdoc />
    public string GetFullPath(string path) => PathRules.TrimTrailingSeparator(Path.GetFullPath(path));

    /// <inheritdoc />
    public string Combine(string first, string second) => Path.Combine(first, second);
}
