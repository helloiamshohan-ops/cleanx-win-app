namespace CleanXWIN.Domain.Models;

/// <summary>Snapshot of real, measured machine state. Never synthesised.</summary>
public sealed class SystemSnapshot
{
    public DateTime CapturedUtc { get; init; } = DateTime.UtcNow;
    public string OperatingSystem { get; init; } = "Unknown";
    public string OsVersion { get; init; } = "Unknown";
    public int WindowsBuild { get; init; }
    public string Edition { get; init; } = "Unknown";
    public string MachineName { get; init; } = string.Empty;
    public string CpuName { get; init; } = "Unknown";
    public int CpuCores { get; init; }
    public int CpuLogicalProcessors { get; init; }
    public ulong TotalPhysicalMemoryBytes { get; init; }
    public ulong AvailablePhysicalMemoryBytes { get; init; }
    public double MemoryLoadPercent { get; init; }
    public bool IsElevated { get; init; }
    public string Architecture { get; init; } = "Unknown";
    public List<DiskInfo> Disks { get; init; } = new();

    public ulong UsedPhysicalMemoryBytes => TotalPhysicalMemoryBytes >= AvailablePhysicalMemoryBytes
        ? TotalPhysicalMemoryBytes - AvailablePhysicalMemoryBytes
        : 0;
}

/// <summary>Volume information reported by the OS for a ready fixed drive.</summary>
public sealed class DiskInfo
{
    public string Name { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string FileSystem { get; init; } = string.Empty;
    public string DriveType { get; init; } = "Unknown";
    public long TotalBytes { get; init; }
    public long FreeBytes { get; init; }
    public bool IsReady { get; init; } = true;
    public bool IsRemovable { get; init; }

    public long UsedBytes => TotalBytes >= FreeBytes ? TotalBytes - FreeBytes : 0;
    public double UsedPercent => TotalBytes > 0 ? (double)UsedBytes / TotalBytes * 100.0 : 0;
}

/// <summary>Entry from the Windows uninstall inventory (registry or MSIX).</summary>
public sealed class InstalledApplication
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string DisplayName { get; init; } = string.Empty;
    public string? Publisher { get; init; }
    public string? Version { get; init; }
    public string? InstallDate { get; init; }
    public string? InstallLocation { get; init; }
    public long? EstimatedSizeBytes { get; init; }
    public string? UninstallString { get; init; }
    public string? QuietUninstallString { get; init; }
    public string Source { get; init; } = "Registry";
    public string? RegistryKeyPath { get; init; }
    public string? ProductCode { get; init; }
    public bool IsSystemComponent { get; init; }
    public bool IsMsix { get; init; }
}

/// <summary>A leftover candidate found after an uninstall. Informational until approved.</summary>
public sealed class LeftoverCandidate
{
    public string Kind { get; init; } = "File";
    public string Path { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public string Explanation { get; init; } = string.Empty;
    public FindingSeverity Severity { get; init; } = FindingSeverity.Low;
    public bool IsSelectedByDefault { get; init; }
}

/// <summary>An entry that starts with Windows or with the user session.</summary>
public sealed class StartupEntry
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get; init; } = string.Empty;
    public string Command { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
    public string? Location { get; init; }
    public string? Publisher { get; init; }
    public bool IsEnabled { get; init; }
    public bool CanToggle { get; init; } = true;
    public bool RequiresReview { get; init; }
    public string? ReviewReason { get; init; }
    public string? RegistryHive { get; init; }
    public string? RegistrySubKey { get; init; }
    public string? ValueName { get; init; }
    public string? FilePath { get; init; }
    public string? TaskPath { get; init; }
}

/// <summary>Request to enable or disable a startup entry.</summary>
public sealed class StartupToggleRequest
{
    public required StartupEntry Entry { get; init; }
    public required bool Enable { get; init; }
}

/// <summary>A registry finding. Findings are informational unless a deterministic change is described.</summary>
public sealed class RegistryFinding
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Category { get; init; } = string.Empty;
    public string KeyPath { get; init; } = string.Empty;
    public string? ValueName { get; init; }
    public string? CurrentValue { get; init; }
    public string? ProposedChange { get; init; }
    public string Reason { get; init; } = string.Empty;
    public FindingSeverity Severity { get; init; } = FindingSeverity.Informational;
    public RegistryActionKind ActionKind { get; init; } = RegistryActionKind.Informational;
    public bool IsSystemProtected { get; init; }
}

/// <summary>Metadata for a registry backup produced with reg.exe export.</summary>
public sealed class RegistryBackupRecord
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string KeyPath { get; init; } = string.Empty;
    public string FilePath { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public string Sha256 { get; init; } = string.Empty;
    public DateTime CreatedUtc { get; init; } = DateTime.UtcNow;
    public bool Verified { get; init; }
    public string? VerificationMessage { get; init; }
}

/// <summary>Node in a disk usage tree.</summary>
public sealed class DiskNode
{
    public string Name { get; init; } = string.Empty;
    public string FullPath { get; init; } = string.Empty;
    public long SizeBytes { get; set; }
    public int FileCount { get; set; }
    public int FolderCount { get; set; }
    public bool IsDirectory { get; init; }
    public string? Extension { get; init; }
    public bool IsAccessible { get; init; } = true;
    public List<DiskNode> Children { get; } = new();
}

/// <summary>A file or folder row used by the deep cleaner and disk analyzer grids.</summary>
public sealed class DiscoveredFile
{
    public string Path { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public DateTime LastWriteUtc { get; init; }
    public string Extension => System.IO.Path.GetExtension(Path);
    public string FileName => System.IO.Path.GetFileName(Path);
    public string? Detail { get; init; }
}

/// <summary>Group of files with identical content, proven by hash.</summary>
public sealed class DuplicateGroup
{
    public string Hash { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public List<DiscoveredFile> Files { get; } = new();

    /// <summary>Bytes that a full de-duplication would recover (all copies minus one).</summary>
    public long PotentialSavings => SizeBytes * Math.Max(0, Files.Count - 1);
}

/// <summary>Extension distribution row for the disk analyzer.</summary>
public sealed class ExtensionStat
{
    public string Extension { get; init; } = string.Empty;
    public long TotalBytes { get; init; }
    public int FileCount { get; init; }
}

/// <summary>Service row for the system tools viewer.</summary>
public sealed class ServiceInfo
{
    public string Name { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string StartMode { get; init; } = string.Empty;
}

/// <summary>Scheduled task row for the system tools viewer.</summary>
public sealed class ScheduledTaskInfo
{
    public string TaskPath { get; init; } = string.Empty;
    public string State { get; init; } = string.Empty;
    public string? LastRunTime { get; init; }
    public string? NextRunTime { get; init; }
    public string? Author { get; init; }
}

/// <summary>Event log row for the diagnostics viewer.</summary>
public sealed class EventLogRecordDto
{
    public DateTime? TimeCreated { get; init; }
    public string LogName { get; init; } = string.Empty;
    public string ProviderName { get; init; } = string.Empty;
    public int Id { get; init; }
    public string Level { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
}

/// <summary>Result of a command or diagnostic tool run.</summary>
public sealed class ProcessResult
{
    public string FileName { get; init; } = string.Empty;
    public string Arguments { get; init; } = string.Empty;
    public int ExitCode { get; init; }
    public string StandardOutput { get; init; } = string.Empty;
    public string StandardError { get; init; } = string.Empty;
    public bool WasElevationRejected { get; init; }
    public bool TimedOut { get; init; }
    public TimeSpan Duration { get; init; }

    public string CombinedOutput => string.IsNullOrWhiteSpace(StandardError)
        ? StandardOutput
        : string.Concat(StandardOutput, Environment.NewLine, StandardError);
}

/// <summary>A tool that can be launched from the system tools page.</summary>
public sealed class SystemToolDefinition
{
    public string Id { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string CommandLine { get; init; } = string.Empty;
    public bool RequiresElevation { get; init; }
    public bool IsLongRunning { get; init; }
    public string ExpectedImpact { get; init; } = string.Empty;
}

/// <summary>Privacy cleaner category with explicit impact descriptions.</summary>
public sealed class PrivacyCategory
{
    public string Id { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Impact { get; init; } = string.Empty;
    public string Group { get; init; } = "Windows";
    public bool RequiresBrowserClosed { get; init; }
    public bool IsSelectedByDefault { get; init; }
    public bool IsImplemented { get; init; } = true;
    public string? UnavailableReason { get; init; }

    /// <summary>Cleanup performed by a dedicated OS mechanism rather than file quarantine.</summary>
    public string? SpecialActionId { get; init; }

    public List<string> Locations { get; init; } = new();
}
