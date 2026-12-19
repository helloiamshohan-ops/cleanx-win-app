namespace CleanXWIN.Windows;

using System.Runtime.Versioning;
using System.Text.Json;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>Windows diagnostics: read-only viewers plus explicitly confirmed privileged launches.</summary>
[SupportedOSPlatform("windows")]
public sealed class SystemToolService : ISystemToolService
{
    private readonly IProcessRunner _processRunner;
    private readonly IPlatformInfo _platform;
    private readonly IAuditLogger _audit;

    public SystemToolService(IProcessRunner processRunner, IPlatformInfo platform, IAuditLogger audit)
    {
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
        _platform = platform ?? throw new ArgumentNullException(nameof(platform));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
    }

    /// <inheritdoc />
    public IReadOnlyList<SystemToolDefinition> GetTools() => new List<SystemToolDefinition>
    {
        new()
        {
            Id = "dns-flush",
            Title = "Flush DNS resolver cache",
            Description = "Runs ipconfig /flushdns to clear cached DNS entries.",
            CommandLine = "ipconfig /flushdns",
            ExpectedImpact = "Cached name resolutions are dropped; the next lookup queries DNS again. No permanent change.",
        },
        new()
        {
            Id = "ipconfig",
            Title = "IP configuration report",
            Description = "Runs ipconfig /all and shows the adapter configuration.",
            CommandLine = "ipconfig /all",
            ExpectedImpact = "Read-only diagnostic output.",
        },
        new()
        {
            Id = "sfc-scan",
            Title = "System File Checker",
            Description = "Runs sfc /scannow to verify protected system files.",
            CommandLine = "sfc /scannow",
            RequiresElevation = true,
            IsLongRunning = true,
            ExpectedImpact = "Scans and repairs protected system files. Requires administrator rights and can take several minutes.",
        },
        new()
        {
            Id = "dism-health",
            Title = "DISM component store health",
            Description = "Runs DISM /Online /Cleanup-Image /CheckHealth and /ScanHealth.",
            CommandLine = "DISM /Online /Cleanup-Image /CheckHealth",
            RequiresElevation = true,
            IsLongRunning = true,
            ExpectedImpact = "Detects component store corruption. Requires administrator rights.",
        },
        new()
        {
            Id = "chkdsk",
            Title = "Disk error check (read-only)",
            Description = "Runs chkdsk on the system volume without repair switches.",
            CommandLine = "chkdsk %SystemDrive%",
            RequiresElevation = true,
            IsLongRunning = true,
            ExpectedImpact = "Read-only verification. No /F or /R switch is ever passed automatically.",
        },
        new()
        {
            Id = "systeminfo",
            Title = "System information",
            Description = "Runs systeminfo and shows the full report.",
            CommandLine = "systeminfo",
            ExpectedImpact = "Read-only diagnostic output.",
        },
        new()
        {
            Id = "powercfg",
            Title = "Active power plan",
            Description = "Runs powercfg /getactivescheme.",
            CommandLine = "powercfg /getactivescheme",
            ExpectedImpact = "Read-only diagnostic output.",
        },
    };

    /// <inheritdoc />
    public async Task<ProcessResult> RunAsync(string toolId, bool userConfirmed, CancellationToken cancellationToken = default)
    {
        var tool = GetTools().FirstOrDefault(t => string.Equals(t.Id, toolId, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Unknown system tool '{toolId}'.", nameof(toolId));

        var requiresConfirmation = tool.RequiresElevation;
        if (requiresConfirmation && !userConfirmed)
        {
            throw new InvalidOperationException($"'{tool.Title}' requires explicit confirmation before it is launched.");
        }

        if (tool.RequiresElevation && !_platform.IsElevated)
        {
            var (fileName, arguments) = SplitCommandLine(tool.CommandLine);
            var launched = _processRunner.LaunchElevated(fileName, arguments, out var error);

            await _audit.LogAsync(new AuditEntry
            {
                Area = "SystemTools",
                Action = tool.Id,
                Subject = tool.CommandLine,
                Outcome = launched ? "ElevationRequested" : "Blocked",
                Detail = launched
                    ? "UAC prompt shown to the user; output is shown in the elevated console window."
                    : error,
            }, cancellationToken).ConfigureAwait(false);

            return new ProcessResult
            {
                FileName = fileName,
                Arguments = arguments,
                ExitCode = launched ? 0 : -1,
                StandardOutput = launched
                    ? "The tool was launched in an elevated window. Its output appears there because a new console cannot be captured."
                    : string.Empty,
                StandardError = error ?? string.Empty,
                WasElevationRejected = !launched,
            };
        }

        var (launchFile, launchArgs) = SplitCommandLine(tool.CommandLine);
        var result = await _processRunner.RunAsync(new ProcessRunRequest
        {
            FileName = launchFile,
            Arguments = launchArgs,
            TimeoutSeconds = tool.IsLongRunning ? 900 : 120,
        }, cancellationToken).ConfigureAwait(false);

        await _audit.LogAsync(new AuditEntry
        {
            Area = "SystemTools",
            Action = tool.Id,
            Subject = tool.CommandLine,
            Outcome = result.ExitCode == 0 ? "Success" : "Failed",
            Detail = $"Exit code {result.ExitCode}",
        }, cancellationToken).ConfigureAwait(false);

        return result;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ServiceInfo>> GetServicesAsync(CancellationToken cancellationToken = default)
    {
        const string script = """
            $ErrorActionPreference = 'SilentlyContinue'
            @(Get-Service | Sort-Object Name | Select-Object Name, DisplayName, @{n='Status';e={$_.Status.ToString()}}, @{n='StartType';e={$_.StartType.ToString()}}) |
                ConvertTo-Json -Compress -Depth 3
            """;

        var elements = await QueryJsonArrayAsync(script, 90, cancellationToken).ConfigureAwait(false);
        return elements.Select(e => new ServiceInfo
        {
            Name = GetString(e, "Name") ?? string.Empty,
            DisplayName = GetString(e, "DisplayName") ?? string.Empty,
            Status = GetString(e, "Status") ?? string.Empty,
            StartMode = GetString(e, "StartType") ?? string.Empty,
        }).Where(s => s.Name.Length > 0).ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ScheduledTaskInfo>> GetScheduledTasksAsync(CancellationToken cancellationToken = default)
    {
        const string script = """
            $ErrorActionPreference = 'SilentlyContinue'
            @(Get-ScheduledTask | Select-Object TaskPath, TaskName, @{n='State';e={$_.State.ToString()}}, Author) |
                ConvertTo-Json -Compress -Depth 3
            """;

        var elements = await QueryJsonArrayAsync(script, 120, cancellationToken).ConfigureAwait(false);
        return elements.Select(e => new ScheduledTaskInfo
        {
            TaskPath = (GetString(e, "TaskPath") ?? string.Empty) + (GetString(e, "TaskName") ?? string.Empty),
            State = GetString(e, "State") ?? string.Empty,
            Author = GetString(e, "Author"),
        }).Where(t => t.TaskPath.Length > 0).OrderBy(t => t.TaskPath, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<EventLogRecordDto>> GetRecentEventLogAsync(int count, CancellationToken cancellationToken = default)
    {
        var script = $$"""
            $ErrorActionPreference = 'SilentlyContinue'
            $events = Get-WinEvent -FilterHashtable @{ LogName = @('System','Application'); Level = @(1,2,3) } -MaxEvents {{Math.Clamp(count, 1, 500)}} |
                Select-Object TimeCreated, LogName, ProviderName, Id, LevelDisplayName, Message
            @($events) | ConvertTo-Json -Compress -Depth 3
            """;

        var elements = await QueryJsonArrayAsync(script, 120, cancellationToken).ConfigureAwait(false);
        return elements.Select(e => new EventLogRecordDto
        {
            TimeCreated = TryParseDate(GetString(e, "TimeCreated")),
            LogName = GetString(e, "LogName") ?? string.Empty,
            ProviderName = GetString(e, "ProviderName") ?? string.Empty,
            Id = int.TryParse(GetString(e, "Id"), out var id) ? id : 0,
            Level = GetString(e, "LevelDisplayName") ?? string.Empty,
            Message = Truncate(GetString(e, "Message"), 300) ?? string.Empty,
        }).ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DiagnosticItem>> GetDriversAsync(CancellationToken cancellationToken = default)
    {
        const string script = """
            $ErrorActionPreference = 'SilentlyContinue'
            @(Get-CimInstance Win32_PnPSignedDriver | Where-Object { $_.DeviceName } |
                Select-Object DeviceName, DriverVersion, Manufacturer, DriverDate, IsSigned |
                Sort-Object DeviceName | Select-Object -First 400) | ConvertTo-Json -Compress -Depth 3
            """;

        var elements = await QueryJsonArrayAsync(script, 150, cancellationToken).ConfigureAwait(false);
        return elements.Select(e =>
        {
            var name = GetString(e, "DeviceName") ?? "Unknown device";
            var version = GetString(e, "DriverVersion") ?? "unknown";
            var manufacturer = GetString(e, "Manufacturer") ?? "unknown vendor";
            var signed = GetString(e, "IsSigned");

            return new DiagnosticItem
            {
                Title = name,
                Status = version,
                Detail = $"{manufacturer} - signed: {signed ?? "unknown"}",
                Explanation = "Driver version reported by Windows Management Instrumentation.",
            };
        }).ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DiagnosticItem>> GetNetworkAdaptersAsync(CancellationToken cancellationToken = default)
    {
        const string script = """
            $ErrorActionPreference = 'SilentlyContinue'
            @(Get-NetAdapter | Select-Object Name, InterfaceDescription, Status, LinkSpeed) |
                ConvertTo-Json -Compress -Depth 3
            """;

        var elements = await QueryJsonArrayAsync(script, 60, cancellationToken).ConfigureAwait(false);
        return elements.Select(e => new DiagnosticItem
        {
            Title = GetString(e, "Name") ?? "Adapter",
            Status = GetString(e, "Status") ?? "Unknown",
            Detail = $"{GetString(e, "InterfaceDescription")} - {GetString(e, "LinkSpeed")}",
            Explanation = "Adapter state reported by the Windows network stack.",
        }).ToList();
    }

    private async Task<List<JsonElement>> QueryJsonArrayAsync(string script, int timeoutSeconds, CancellationToken cancellationToken)
    {
        var result = await PowerShellHelper.RunAsync(_processRunner, script, timeoutSeconds, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.StandardOutput))
        {
            return new List<JsonElement>();
        }

        try
        {
            using var document = JsonDocument.Parse(result.StandardOutput.Trim());
            return document.RootElement.ValueKind == JsonValueKind.Array
                ? document.RootElement.EnumerateArray().Select(e => e.Clone()).ToList()
                : new List<JsonElement> { document.RootElement.Clone() };
        }
        catch (JsonException)
        {
            return new List<JsonElement>();
        }
    }

    private static string? GetString(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (!string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return property.Value.ValueKind switch
            {
                JsonValueKind.String => property.Value.GetString(),
                JsonValueKind.Number => property.Value.ToString(),
                JsonValueKind.True => "True",
                JsonValueKind.False => "False",
                _ => null,
            };
        }

        return null;
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }

    private static DateTime? TryParseDate(string? value) =>
        DateTime.TryParse(value, out var parsed) ? parsed : null;

    private static (string FileName, string Arguments) SplitCommandLine(string commandLine)
    {
        var space = commandLine.IndexOf(' ');
        if (space < 0)
        {
            return (ResolveExecutable(commandLine), string.Empty);
        }

        return (ResolveExecutable(commandLine[..space]), commandLine[(space + 1)..]);
    }

    private static string ResolveExecutable(string name)
    {
        if (name.Contains('\\', StringComparison.Ordinal) || name.Contains('/', StringComparison.Ordinal))
        {
            return name;
        }

        return name.ToLowerInvariant() switch
        {
            "ipconfig" or "chkdsk" or "systeminfo" or "sfc" or "dism" or "sc" or "schtasks" or "reg" or "powercfg"
                => Path.Combine(Environment.SystemDirectory, name + ".exe"),
            _ => name,
        };
    }
}
