namespace CleanXWIN.Windows;

using System.Security.Principal;
using CleanXWIN.Domain.Abstractions;

/// <summary>Platform facts resolved through documented Windows APIs.</summary>
public sealed class WindowsPlatformInfo : IPlatformInfo
{
    private readonly Lazy<int> _build;
    private readonly Lazy<bool> _elevated;

    public WindowsPlatformInfo()
    {
        _build = new Lazy<int>(ReadWindowsBuild);
        _elevated = new Lazy<bool>(ReadElevation);
        AppDataDirectoryPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CleanXWIN");
    }

    /// <inheritdoc />
    public int WindowsBuild => _build.Value;

    /// <inheritdoc />
    public bool IsWindows => OperatingSystem.IsWindows();

    /// <inheritdoc />
    public bool IsElevated => _elevated.Value;

    /// <inheritdoc />
    public string MachineName => Environment.MachineName;

    /// <inheritdoc />
    public string AppDataDirectory => EnsureDirectory(AppDataDirectoryPath);

    private string AppDataDirectoryPath { get; }

    /// <inheritdoc />
    public string ExpandEnvironmentVariables(string value) => Environment.ExpandEnvironmentVariables(value ?? string.Empty);

    /// <inheritdoc />
    public string? GetKnownFolder(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        switch (key.Trim().ToUpperInvariant())
        {
            case "WINDOWS":
            case "WINDIR":
                return Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            case "SYSTEM32":
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32");
            case "SYSWOW64":
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SysWOW64");
            case "WINSXS":
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "WinSxS");
            case "SERVICING":
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "servicing");
            case "ASSEMBLY":
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "assembly");
            case "FONTS":
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts");
            case "BOOT":
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Boot");
            case "PROGRAMFILES":
                return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            case "PROGRAMFILESX86":
                return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            case "PROGRAMDATA":
                return Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            case "USERPROFILE":
                return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            case "TEMP":
                return Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar);
            case "LOCALAPPDATA":
                return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            case "ROAMINGAPPDATA":
            case "APPDATA":
                return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            case "STARTUP":
                return Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            case "COMMONSTARTUP":
                return Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup);
            case "DESKTOP":
                return Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            case "MYDOCUMENTS":
                return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            case "SYSTEMDRIVE":
                return Path.GetPathRoot(Environment.SystemDirectory);
            case "PROGRAMDATA_MICROSOFT":
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft");
            default:
                return null;
        }
    }

    private static string EnsureDirectory(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Fall back to the temp directory if the profile is read-only.
            return Path.Combine(Path.GetTempPath(), "CleanXWIN");
        }

        return path;
    }

    private static int ReadWindowsBuild()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            if (key?.GetValue("CurrentBuildNumber") is string build && int.TryParse(build, out var parsed))
            {
                return parsed;
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // Ignored: build number is informational.
        }

        return 0;
    }

    private static bool ReadElevation()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;
        }
    }
}
