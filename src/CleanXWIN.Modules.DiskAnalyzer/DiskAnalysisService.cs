namespace CleanXWIN.Modules.DiskAnalyzer;

using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>
/// Disk usage analysis producing a treemap-ready tree, the largest files and an extension
/// distribution. Traversal is asynchronous-friendly, cancellable, skips reparse points and records
/// access errors instead of failing the whole scan.
/// </summary>
public sealed class DiskAnalysisService : IDiskAnalysisService
{
    private const int MaxTopFiles = 100;
    private const int MaxNodesPerDirectory = 60;

    private static readonly string[] ExcludedDirectoryNames =
    {
        "$Recycle.Bin", "System Volume Information", "$WinREAgent",
    };

    private readonly IFileSystem _fileSystem;

    public DiskAnalysisService(IFileSystem fileSystem)
    {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    }

    /// <inheritdoc />
    public Task<DiskAnalysisResult> AnalyzeAsync(
        string rootPath,
        int maxDepth,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(rootPath))
        {
            throw new ArgumentException("A root path is required.", nameof(rootPath));
        }

        if (!_fileSystem.DirectoryExists(rootPath))
        {
            throw new DirectoryNotFoundException("The selected folder does not exist: " + rootPath);
        }

        var started = DateTime.UtcNow;
        var result = new DiskAnalysisResult { RootPath = rootPath };
        var topFiles = new List<DiscoveredFile>();
        var extensionBytes = new Dictionary<string, (long Bytes, int Count)>(StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();

        var root = BuildDirectoryNode(rootPath, 0, Math.Max(1, maxDepth), topFiles, extensionBytes, errors, progress, cancellationToken);

        result.Root = root;
        result.TotalBytes = root.SizeBytes;
        result.TotalFiles = root.FileCount;
        result.TotalFolders = root.FolderCount;
        result.Errors.AddRange(errors.Take(50));
        result.Duration = DateTime.UtcNow - started;

        foreach (var file in topFiles.OrderByDescending(f => f.SizeBytes).Take(MaxTopFiles))
        {
            result.LargestFiles.Add(file);
        }

        foreach (var (extension, stats) in extensionBytes.OrderByDescending(pair => pair.Value.Bytes).Take(40))
        {
            result.Extensions.Add(new ExtensionStat
            {
                Extension = string.IsNullOrEmpty(extension) ? "(none)" : extension,
                TotalBytes = stats.Bytes,
                FileCount = stats.Count,
            });
        }

        return Task.FromResult(result);
    }

    private DiskNode BuildDirectoryNode(
        string path,
        int depth,
        int maxDepth,
        List<DiscoveredFile> topFiles,
        Dictionary<string, (long Bytes, int Count)> extensionBytes,
        List<string> errors,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var node = new DiskNode
        {
            Name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar)) is { Length: > 0 } name ? name : path,
            FullPath = path,
            IsDirectory = true,
        };

        string[] files;
        try
        {
            files = Directory.GetFiles(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            node.IsAccessible = false;
            errors.Add($"Access denied: {path}");
            return node;
        }

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            long size;
            DateTime lastWrite;
            try
            {
                size = _fileSystem.GetFileSize(file);
                lastWrite = _fileSystem.GetLastWriteTimeUtc(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            node.SizeBytes += size;
            node.FileCount++;
            topFiles.Add(new DiscoveredFile { Path = file, SizeBytes = size, LastWriteUtc = lastWrite });

            var extension = Path.GetExtension(file);
            var current = extensionBytes.TryGetValue(extension, out var stats) ? stats : (0L, 0);
            extensionBytes[extension] = (current.Item1 + size, current.Item2 + 1);
        }

        if (depth >= maxDepth)
        {
            return node;
        }

        string[] directories;
        try
        {
            directories = Directory.GetDirectories(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return node;
        }

        var children = new List<DiskNode>();

        foreach (var directory in directories)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var leaf = Path.GetFileName(directory);
            if (ExcludedDirectoryNames.Contains(leaf, StringComparer.OrdinalIgnoreCase) || _fileSystem.IsReparsePoint(directory))
            {
                continue;
            }

            var child = BuildDirectoryNode(directory, depth + 1, maxDepth, topFiles, extensionBytes, errors, progress, cancellationToken);
            children.Add(child);

            node.SizeBytes += child.SizeBytes;
            node.FileCount += child.FileCount;
            node.FolderCount += child.FolderCount + 1;

            progress?.Report(new ScanProgress("disk-analyzer", directory, node.FileCount, node.SizeBytes, null));
        }

        foreach (var child in children.OrderByDescending(c => c.SizeBytes).Take(MaxNodesPerDirectory))
        {
            node.Children.Add(child);
        }

        return node;
    }
}
