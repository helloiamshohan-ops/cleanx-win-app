namespace CleanXWIN.Windows;

using System.Globalization;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using CleanXWIN.Shared;

/// <summary>
/// Optimizer backed by real measurements and documented settings only. No registry "tweaks", no RAM
/// cleaners, no service disabling: every data point is either measured or read from a supported
/// Windows configuration location, and every change is reversible and explained.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class SystemOptimizerService : ISystemOptimizerService
{
    private const string StorageSenseKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy";
    private const string BackgroundAppsKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications";

    private readonly IRegistryAccessor _registry;
    private readonly IProcessRunner _processRunner;
    private readonly ISystemInfoService _systemInfo;
    private readonly IRegistryBackupService _registryBackup;
    private readonly IAuditLogger _audit;

    public SystemOptimizerService(
        IRegistryAccessor registry,
        IProcessRunner processRunner,
        ISystemInfoService systemInfo,
        IRegistryBackupService registryBackup,
        IAuditLogger audit)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
        _registryBackup = registryBackup ?? throw new ArgumentNullException(nameof(registryBackup));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
    }

    /// <inheritdoc />
    public async Task<OptimizerReport> GetReportAsync(CancellationToken cancellationToken = default)
    {
        var snapshot = await _systemInfo.GetSnapshotAsync(cancellationToken).ConfigureAwait(false);
        var primaryDisk = snapshot.Disks.FirstOrDefault(d => d.IsReady);

        var memorySummary = string.Format(
            CultureInfo.InvariantCulture,
            "{0} total, {1} in use ({2:0.#}%), {3} available",
            Humanize.Bytes((long)snapshot.TotalPhysicalMemoryBytes),
            Humanize.Bytes((long)snapshot.UsedPhysicalMemoryBytes),
            snapshot.MemoryLoadPercent,
            Humanize.Bytes((long)snapshot.AvailablePhysicalMemoryBytes));

        var diskSummary = primaryDisk is null
            ? "No ready volume was reported."
            : string.Format(
                CultureInfo.InvariantCulture,
                "{0}: {1} free of {2} ({3:0.#}% used)",
                primaryDisk.Name,
                Humanize.Bytes(primaryDisk.FreeBytes),
                Humanize.Bytes(primaryDisk.TotalBytes),
                primaryDisk.UsedPercent);

        var powerPlan = await ReadActivePowerPlanAsync(cancellationToken).ConfigureAwait(false);
        var storageSense = ReadStorageSense();
        var updateState = await ReadServiceStateAsync("wuauserv", cancellationToken).ConfigureAwait(false);
        var network = await ReadNetworkSummaryAsync(cancellationToken).ConfigureAwait(false);

        var report = new OptimizerReport
        {
            CapturedUtc = DateTime.UtcNow,
            MemorySummary = memorySummary,
            DiskSummary = diskSummary,
            PowerPlanName = powerPlan,
            StorageSenseEnabled = storageSense,
            StorageSenseSummary = storageSense
                ? "Storage Sense is enabled, so Windows can remove temporary files automatically."
                : "Storage Sense is disabled. Enabling it lets Windows clean temporary files on its own schedule.",
            WindowsUpdateSummary = updateState,
            NetworkSummary = network,
            BackgroundAppsSummary = ReadBackgroundAppsSummary(),
        };

        if (primaryDisk is not null && primaryDisk.UsedPercent >= 90)
        {
            report.Diagnostics.Add(new DiagnosticItem
            {
                Title = "Low disk space",
                Status = $"{primaryDisk.UsedPercent:0.#}% used",
                Detail = Humanize.Bytes(primaryDisk.FreeBytes) + " free",
                Explanation = "Windows needs free space for updates, the page file and temporary files.",
                Severity = FindingSeverity.High,
            });
        }

        report.Diagnostics.Add(new DiagnosticItem
        {
            Title = "Active power plan",
            Status = report.PowerPlanName,
            Detail = "Reported by powercfg /getactivescheme.",
            Explanation = "Power plans trade performance against battery life. Change them in Windows Settings > System > Power.",
            Reversibility = "Not modified by CleanX WIN.",
        });

        report.Diagnostics.Add(new DiagnosticItem
        {
            Title = "Windows Update service",
            Status = report.WindowsUpdateSummary,
            Detail = "State reported by the Service Control Manager.",
            Explanation = "CleanX WIN never disables or reconfigures Windows Update.",
            Reversibility = "Not modified by CleanX WIN.",
        });

        report.Diagnostics.Add(new DiagnosticItem
        {
            Title = "Memory management",
            Status = $"{snapshot.MemoryLoadPercent:0.#}% in use",
            Detail = report.MemorySummary,
            Explanation = "CleanX WIN does not implement RAM cleaners: Windows manages memory better than any user-mode 'booster'.",
            Reversibility = "No change is applied.",
        });

        return report;
    }

    /// <inheritdoc />
    public async Task<bool> TrySetStorageSenseEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
        // A backup is taken first so the change can always be reversed.
        await _registryBackup.BackupKeyAsync("HKCU\\" + StorageSenseKey, cancellationToken).ConfigureAwait(false);

        var value = enabled ? "1" : "0";
        var ok = _registry.TrySetValue(RegistryHiveKind.CurrentUser, StorageSenseKey, "01", value, out var error);

        await _audit.LogAsync(new AuditEntry
        {
            Area = "Optimizer",
            Action = "SetStorageSense",
            Subject = "HKCU\\" + StorageSenseKey + "\\01",
            Outcome = ok ? "Success" : "Failed",
            Detail = ok ? $"Set to {value} (registry backup created)." : error,
        }, cancellationToken).ConfigureAwait(false);

        return ok;
    }

    private bool ReadStorageSense()
    {
        var value = _registry.GetValue(RegistryHiveKind.CurrentUser, StorageSenseKey, "01");
        return value?.Value == "1";
    }

    private string ReadBackgroundAppsSummary()
    {
        var value = _registry.GetValue(RegistryHiveKind.CurrentUser, BackgroundAppsKey, "GlobalUserDisabled");
        return value?.Value switch
        {
            "1" => "Background apps are disabled by policy for this user.",
            "0" => "Background apps are allowed for this user.",
            _ => "Background app policy is not configured (Windows default).",
        };
    }

    private async Task<string> ReadActivePowerPlanAsync(CancellationToken cancellationToken)
    {
        var result = await _processRunner.RunAsync(new ProcessRunRequest
        {
            FileName = Path.Combine(Environment.SystemDirectory, "powercfg.exe"),
            Arguments = "/getactivescheme",
            TimeoutSeconds = 30,
        }, cancellationToken).ConfigureAwait(false);

        if (result.ExitCode != 0)
        {
            return "Unavailable";
        }

        var match = Regex.Match(result.StandardOutput, @"\((?<name>[^)]+)\)");
        return match.Success ? match.Groups["name"].Value : result.StandardOutput.Trim();
    }

    private async Task<string> ReadServiceStateAsync(string serviceName, CancellationToken cancellationToken)
    {
        var result = await _processRunner.RunAsync(new ProcessRunRequest
        {
            FileName = Path.Combine(Environment.SystemDirectory, "sc.exe"),
            Arguments = $"query {serviceName}",
            TimeoutSeconds = 30,
        }, cancellationToken).ConfigureAwait(false);

        if (result.ExitCode != 0)
        {
            return "Unavailable";
        }

        foreach (var line in result.StandardOutput.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("STATE", StringComparison.OrdinalIgnoreCase))
            {
                var parts = trimmed.Split(':', 2);
                return parts.Length == 2 ? parts[1].Trim() : trimmed;
            }
        }

        return "Unknown";
    }

    private async Task<string> ReadNetworkSummaryAsync(CancellationToken cancellationToken)
    {
        const string script = """
            $ErrorActionPreference = 'SilentlyContinue'
            $cfg = Get-NetIPConfiguration | Where-Object { $_.IPv4Address -ne $null } | Select-Object -First 1
            if ($cfg) {
                $ip = ($cfg.IPv4Address | Select-Object -First 1).IPAddress
                $gw = ($cfg.IPv4DefaultGateway | Select-Object -First 1).NextHop
                "{0} | IPv4 {1} | gateway {2}" -f $cfg.InterfaceAlias, $ip, $gw
            } else {
                "No active IPv4 configuration was detected."
            }
            """;

        var result = await PowerShellHelper.RunAsync(_processRunner, script, 45, cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 && !string.IsNullOrWhiteSpace(result.StandardOutput)
            ? result.StandardOutput.Trim()
            : "Network configuration unavailable.";
    }
}
