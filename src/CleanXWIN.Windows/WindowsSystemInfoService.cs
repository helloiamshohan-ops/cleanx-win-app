namespace CleanXWIN.Windows;

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>Reads real machine state through documented Windows APIs. No synthetic values.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsSystemInfoService : ISystemInfoService
{
    private readonly IPlatformInfo _platform;

    public WindowsSystemInfoService(IPlatformInfo platform)
    {
        _platform = platform ?? throw new ArgumentNullException(nameof(platform));
    }

    /// <inheritdoc />
    public Task<SystemSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default)
    {
        var memory = QueryMemory();

        var snapshot = new SystemSnapshot
        {
            CapturedUtc = DateTime.UtcNow,
            OperatingSystem = ReadOsName(),
            OsVersion = Environment.OSVersion.Version.ToString(),
            WindowsBuild = _platform.WindowsBuild,
            Edition = ReadEdition(),
            MachineName = Environment.MachineName,
            CpuName = ReadCpuName(),
            CpuCores = ReadCpuCores(),
            CpuLogicalProcessors = Environment.ProcessorCount,
            TotalPhysicalMemoryBytes = memory.TotalPhys,
            AvailablePhysicalMemoryBytes = memory.AvailPhys,
            MemoryLoadPercent = memory.LoadPercent,
            IsElevated = _platform.IsElevated,
            Architecture = RuntimeInformation.OSArchitecture.ToString(),
            Disks = ReadDisks(),
        };

        return Task.FromResult(snapshot);
    }

    private static List<DiskInfo> ReadDisks()
    {
        var disks = new List<DiskInfo>();

        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady)
                {
                    disks.Add(new DiskInfo
                    {
                        Name = drive.Name,
                        DriveType = drive.DriveType.ToString(),
                        IsReady = false,
                        IsRemovable = drive.DriveType is DriveType.Removable or DriveType.Network,
                    });
                    continue;
                }

                disks.Add(new DiskInfo
                {
                    Name = drive.Name,
                    Label = SafeVolumeLabel(drive),
                    FileSystem = drive.DriveFormat,
                    DriveType = drive.DriveType.ToString(),
                    TotalBytes = drive.TotalSize,
                    FreeBytes = drive.AvailableFreeSpace,
                    IsReady = true,
                    IsRemovable = drive.DriveType is DriveType.Removable or DriveType.Network,
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                disks.Add(new DiskInfo { Name = drive.Name, DriveType = drive.DriveType.ToString(), IsReady = false });
            }
        }

        return disks;
    }

    private static string SafeVolumeLabel(DriveInfo drive)
    {
        try
        {
            return drive.VolumeLabel;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    private static string ReadOsName()
    {
        var isWindows11 = Environment.OSVersion.Version.Build >= 22000;
        return isWindows11 ? "Windows 11" : "Windows 10";
    }

    private static string ReadEdition()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var edition = key?.GetValue("ProductName") as string;
            var displayVersion = key?.GetValue("DisplayVersion") as string;
            if (string.IsNullOrWhiteSpace(edition))
            {
                return "Unknown";
            }

            return string.IsNullOrWhiteSpace(displayVersion) ? edition : $"{edition} ({displayVersion})";
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return "Unknown";
        }
    }

    private static string ReadCpuName()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return key?.GetValue("ProcessorNameString") as string ?? RuntimeInformation.ProcessArchitecture.ToString();
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return "Unknown";
        }
    }

    private static int ReadCpuCores()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            if (key?.GetValue("NumberOfCores") is int cores && cores > 0)
            {
                return cores;
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // Fall through to a logical-processor estimate.
        }

        return Environment.ProcessorCount;
    }

    private static MemoryStatus QueryMemory()
    {
        var status = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref status))
        {
            return new MemoryStatus(0, 0, 0);
        }

        return new MemoryStatus(status.ullTotalPhys, status.ullAvailPhys, status.dwMemoryLoad);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    private readonly record struct MemoryStatus(ulong TotalPhys, ulong AvailPhys, double LoadPercent);
}
