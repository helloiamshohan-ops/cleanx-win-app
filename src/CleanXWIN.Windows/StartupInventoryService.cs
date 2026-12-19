namespace CleanXWIN.Windows;

using System.Runtime.Versioning;
using System.Text.Json;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>
/// Startup inventory across startup folders, Run/RunOnce keys and logon/boot scheduled tasks.
/// Entries are never deleted without a backup: a disabled registry value or shortcut is recorded
/// so it can be restored exactly, and security software is refused outright.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class StartupInventoryService : IStartupInventoryService
{
    private static readonly string[] SecurityTokens =
    {
        "defender", "msmpeng", "securityhealth", "windows security", "wdav", "smartscreen",
        "avg", "avast", "avira", "bitdefender", "kaspersky", "norton", "mcafee", "eset",
        "sophos", "malwarebytes", "trend micro", "crowdstrike", "sentinelone", "cylance",
    };

    private static readonly (string Hive, string SubKey)[] RunLocations =
    {
        ("HKCU", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run"),
        ("HKCU", @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce"),
        ("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run"),
        ("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce"),
        ("HKLM32", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run"),
    };

    private readonly IRegistryAccessor _registry;
    private readonly IFileSystem _fileSystem;
    private readonly IProcessRunner _processRunner;
    private readonly IPlatformInfo _platform;
    private readonly StartupBackupStore _backups;
    private readonly IAuditLogger _audit;

    public StartupInventoryService(
        IRegistryAccessor registry,
        IFileSystem fileSystem,
        IProcessRunner processRunner,
        IPlatformInfo platform,
        StartupBackupStore backups,
        IAuditLogger audit)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
        _platform = platform ?? throw new ArgumentNullException(nameof(platform));
        _backups = backups ?? throw new ArgumentNullException(nameof(backups));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<StartupEntry>> GetEntriesAsync(CancellationToken cancellationToken = default)
    {
        var entries = new List<StartupEntry>();

        ReadStartupFolders(entries);
        ReadRunKeys(entries);
        entries.AddRange(await ReadScheduledStartupTasksAsync(cancellationToken).ConfigureAwait(false));

        return entries.OrderBy(e => e.Source).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <inheritdoc />
    public async Task<bool> SetEnabledAsync(StartupToggleRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var entry = request.Entry;

        if (IsSecuritySoftware(entry))
        {
            await _audit.LogAsync(new AuditEntry
            {
                Area = "Startup",
                Action = request.Enable ? "Enable" : "Disable",
                Subject = entry.Name,
                Outcome = "Blocked",
                Detail = "Security software startup entries are never modified.",
            }, cancellationToken).ConfigureAwait(false);
            return false;
        }

        if (!entry.CanToggle)
        {
            return false;
        }

        if (string.Equals(entry.Source, "Startup folder", StringComparison.OrdinalIgnoreCase))
        {
            return await ToggleFolderEntryAsync(entry, request.Enable, cancellationToken).ConfigureAwait(false);
        }

        if (string.Equals(entry.Source, "Scheduled task", StringComparison.OrdinalIgnoreCase))
        {
            return await ToggleScheduledTaskAsync(entry, request.Enable, cancellationToken).ConfigureAwait(false);
        }

        return await ToggleRegistryEntryAsync(entry, request.Enable, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>True when an entry belongs to known security software.</summary>
    public static bool IsSecuritySoftware(StartupEntry entry)
    {
        var text = $"{entry.Name} {entry.Command} {entry.FilePath} {entry.Publisher}".ToLowerInvariant();
        return SecurityTokens.Any(token => text.Contains(token, StringComparison.Ordinal));
    }

    private void ReadStartupFolders(List<StartupEntry> entries)
    {
        var locations = new (string Path, string Source)[]
        {
            (_platform.GetKnownFolder("Startup") ?? string.Empty, "Startup folder"),
            (_platform.GetKnownFolder("CommonStartup") ?? string.Empty, "Startup folder (all users)"),
        };

        foreach (var (path, source) in locations)
        {
            if (string.IsNullOrWhiteSpace(path) || !_fileSystem.DirectoryExists(path))
            {
                continue;
            }

            foreach (var file in _fileSystem.EnumerateFiles(path, recurse: false, excludedDirectoryNames: null, onError: null))
            {
                var fileName = Path.GetFileName(file);
                if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var isDisabled = fileName.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
                entries.Add(new StartupEntry
                {
                    Id = "folder:" + file,
                    Name = isDisabled ? Path.GetFileNameWithoutExtension(fileName) : fileName,
                    Command = file,
                    FilePath = file,
                    Source = source,
                    Location = path,
                    IsEnabled = !isDisabled,
                    CanToggle = true,
                    RequiresReview = isDisabled,
                    ReviewReason = isDisabled ? "Shortcut was disabled earlier by CleanX WIN and can be re-enabled." : null,
                });
            }
        }
    }

    private void ReadRunKeys(List<StartupEntry> entries)
    {
        foreach (var (hiveName, subKey) in RunLocations)
        {
            var hive = hiveName switch
            {
                "HKCU" => RegistryHiveKind.CurrentUser,
                "HKLM32" => RegistryHiveKind.LocalMachine32,
                _ => RegistryHiveKind.LocalMachine,
            };

            foreach (var value in _registry.GetValues(hive, subKey))
            {
                var command = value.Value ?? string.Empty;
                var target = ExtractExecutablePath(command);

                var requiresReview = false;
                string? reason = null;

                if (!string.IsNullOrWhiteSpace(target) && !_fileSystem.FileExists(target))
                {
                    requiresReview = true;
                    reason = "The referenced executable no longer exists.";
                }
                else if (target.Contains("\\Temp\\", StringComparison.OrdinalIgnoreCase))
                {
                    requiresReview = true;
                    reason = "The entry points to a temporary folder, which is unusual for legitimate software.";
                }

                var entry = new StartupEntry
                {
                    Id = $"reg:{hiveName}:{subKey}:{value.Name}",
                    Name = string.IsNullOrWhiteSpace(value.Name) ? "(default)" : value.Name,
                    Command = command,
                    FilePath = target,
                    Source = hiveName switch
                    {
                        "HKCU" => "Registry (current user)",
                        "HKLM32" => "Registry (32-bit)",
                        _ => "Registry (all users)",
                    },
                    Location = hiveName + "\\" + subKey,
                    RegistryHive = hiveName,
                    RegistrySubKey = subKey,
                    ValueName = value.Name,
                    IsEnabled = true,
                    CanToggle = true,
                    RequiresReview = requiresReview,
                    ReviewReason = reason,
                };

                if (IsSecuritySoftware(entry))
                {
                    entry = CloneWithToggle(entry, canToggle: false, reason: "Security software startup entries are never disabled by CleanX WIN.");
                }

                entries.Add(entry);
            }
        }

        // Remembered (disabled) registry entries remain visible so they can be restored.
    }

    private async Task<IReadOnlyList<StartupEntry>> ReadScheduledStartupTasksAsync(CancellationToken cancellationToken)
    {
        const string script = """
            $ErrorActionPreference = 'SilentlyContinue'
            $tasks = Get-ScheduledTask | Where-Object {
                $_.State -ne 'Disabled' -or $true
            } | Where-Object {
                $t = $_
                $logon = $t.Triggers | Where-Object { $_.CimClass.CimClassName -in @('MSFT_TaskLogonTrigger','MSFT_TaskBootTrigger') }
                $logon -ne $null
            } | Select-Object TaskPath, TaskName, State
            @($tasks) | Select-Object -First 200 | ConvertTo-Json -Compress -Depth 3
            """;

        var result = await PowerShellHelper.RunAsync(_processRunner, script, 90, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.StandardOutput))
        {
            return Array.Empty<StartupEntry>();
        }

        var entries = new List<StartupEntry>();

        try
        {
            using var document = JsonDocument.Parse(result.StandardOutput.Trim());
            var elements = document.RootElement.ValueKind == JsonValueKind.Array
                ? document.RootElement.EnumerateArray().ToList()
                : new List<JsonElement> { document.RootElement };

            foreach (var element in elements)
            {
                if (element.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var taskPath = GetString(element, "TaskPath") ?? "\\";
                var taskName = GetString(element, "TaskName") ?? string.Empty;
                if (string.IsNullOrWhiteSpace(taskName))
                {
                    continue;
                }

                var state = GetString(element, "State") ?? "Unknown";
                var fullPath = (taskPath.TrimEnd('\\') + "\\" + taskName).Replace("\\\\", "\\", StringComparison.Ordinal);
                if (!fullPath.StartsWith('\\'))
                {
                    fullPath = "\\" + fullPath;
                }

                entries.Add(new StartupEntry
                {
                    Id = "task:" + fullPath,
                    Name = taskName,
                    Command = "Task Scheduler: " + fullPath,
                    Source = "Scheduled task",
                    Location = taskPath,
                    TaskPath = fullPath,
                    IsEnabled = !string.Equals(state, "Disabled", StringComparison.OrdinalIgnoreCase),
                    CanToggle = !fullPath.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase),
                    RequiresReview = fullPath.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase),
                    ReviewReason = fullPath.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase)
                        ? "Windows system tasks are view-only."
                        : null,
                });
            }
        }
        catch (JsonException)
        {
            return Array.Empty<StartupEntry>();
        }

        return entries;
    }

    private async Task<bool> ToggleRegistryEntryAsync(StartupEntry entry, bool enable, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(entry.RegistrySubKey) || entry.ValueName is null || string.IsNullOrWhiteSpace(entry.RegistryHive))
        {
            return false;
        }

        var hive = entry.RegistryHive switch
        {
            "HKCU" => RegistryHiveKind.CurrentUser,
            "HKLM32" => RegistryHiveKind.LocalMachine32,
            _ => RegistryHiveKind.LocalMachine,
        };

        if (enable)
        {
            var remembered = (await _backups.GetAllAsync(cancellationToken).ConfigureAwait(false))
                .FirstOrDefault(b => b.RegistryHive == entry.RegistryHive
                    && b.SubKey == entry.RegistrySubKey
                    && b.ValueName == entry.ValueName);

            if (remembered is null)
            {
                return false;
            }

            var ok = _registry.TrySetValue(hive, entry.RegistrySubKey, entry.ValueName, remembered.Command, out var error);
            if (ok)
            {
                await _backups.ForgetAsync(remembered.Id, cancellationToken).ConfigureAwait(false);
            }

            await AuditAsync(entry, enable, ok, error, cancellationToken).ConfigureAwait(false);
            return ok;
        }

        var command = entry.Command;
        await _backups.RememberRegistryValueAsync(new StartupBackupStore.Entry
        {
            Name = entry.Name,
            RegistryHive = entry.RegistryHive,
            SubKey = entry.RegistrySubKey,
            ValueName = entry.ValueName,
            Command = command,
        }, cancellationToken).ConfigureAwait(false);

        var deleted = _registry.TryDeleteValue(hive, entry.RegistrySubKey, entry.ValueName, out var deleteError);
        await AuditAsync(entry, enable, deleted, deleteError, cancellationToken).ConfigureAwait(false);
        return deleted;
    }

    private async Task<bool> ToggleFolderEntryAsync(StartupEntry entry, bool enable, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(entry.FilePath))
        {
            return false;
        }

        var current = entry.FilePath;
        var disabledPath = current + ".disabled";

        var ok = false;
        string? error = null;

        try
        {
            if (enable)
            {
                if (_fileSystem.FileExists(disabledPath))
                {
                    _fileSystem.MoveFile(disabledPath, current, overwrite: false);
                    ok = true;
                }
                else
                {
                    error = "No disabled copy of this shortcut was found.";
                }
            }
            else if (_fileSystem.FileExists(current))
            {
                _fileSystem.MoveFile(current, disabledPath, overwrite: true);
                await _backups.RememberFileAsync(new StartupBackupStore.Entry
                {
                    Name = entry.Name,
                    OriginalFilePath = current,
                }, cancellationToken).ConfigureAwait(false);
                ok = true;
            }
            else
            {
                error = "The startup shortcut no longer exists.";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
        }

        await AuditAsync(entry, enable, ok, error, cancellationToken).ConfigureAwait(false);
        return ok;
    }

    private async Task<bool> ToggleScheduledTaskAsync(StartupEntry entry, bool enable, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(entry.TaskPath))
        {
            return false;
        }

        var schtasks = Path.Combine(Environment.SystemDirectory, "schtasks.exe");
        var arguments = $"/Change /TN \"{entry.TaskPath}\" {(enable ? "/ENABLE" : "/DISABLE")}";

        var result = await _processRunner.RunAsync(new ProcessRunRequest
        {
            FileName = schtasks,
            Arguments = arguments,
            TimeoutSeconds = 60,
        }, cancellationToken).ConfigureAwait(false);

        await AuditAsync(entry, enable, result.ExitCode == 0, result.CombinedOutput.Trim(), cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0;
    }

    private Task AuditAsync(StartupEntry entry, bool enable, bool success, string? detail, CancellationToken cancellationToken) =>
        _audit.LogAsync(new AuditEntry
        {
            Area = "Startup",
            Action = enable ? "EnableStartupEntry" : "DisableStartupEntry",
            Subject = entry.Name,
            Outcome = success ? "Success" : "Failed",
            Detail = detail,
        }, cancellationToken);

    private static StartupEntry CloneWithToggle(StartupEntry source, bool canToggle, string reason) => new()
    {
        Id = source.Id,
        Name = source.Name,
        Command = source.Command,
        Source = source.Source,
        Location = source.Location,
        Publisher = source.Publisher,
        IsEnabled = source.IsEnabled,
        CanToggle = canToggle,
        RequiresReview = true,
        ReviewReason = reason,
        RegistryHive = source.RegistryHive,
        RegistrySubKey = source.RegistrySubKey,
        ValueName = source.ValueName,
        FilePath = source.FilePath,
        TaskPath = source.TaskPath,
    };

    private static string ExtractExecutablePath(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return string.Empty;
        }

        var trimmed = command.Trim();
        if (trimmed.StartsWith('"'))
        {
            var end = trimmed.IndexOf('"', 1);
            return end > 1 ? trimmed[1..end] : trimmed.Trim('"');
        }

        var space = trimmed.IndexOf(' ');
        return space > 0 ? trimmed[..space] : trimmed;
    }

    private static string? GetString(JsonElement element, string propertyName)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : property.Value.ToString();
            }
        }

        return null;
    }
}
