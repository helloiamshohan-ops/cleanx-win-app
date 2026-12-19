namespace CleanXWIN.Windows;

using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>
/// Application inventory from the documented uninstall registry keys plus MSIX packages queried
/// through Get-AppxPackage. Only real, readable values are reported.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ApplicationInventoryService : IApplicationInventoryService
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    private readonly IRegistryAccessor _registry;
    private readonly IProcessRunner _processRunner;
    private readonly IPlatformInfo _platform;

    public ApplicationInventoryService(IRegistryAccessor registry, IProcessRunner processRunner, IPlatformInfo platform)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
        _platform = platform ?? throw new ArgumentNullException(nameof(platform));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<InstalledApplication>> GetInstalledApplicationsAsync(CancellationToken cancellationToken = default)
    {
        var applications = new List<InstalledApplication>();

        ReadUninstallKey(RegistryHiveKind.LocalMachine, UninstallKey, applications);
        ReadUninstallKey(RegistryHiveKind.LocalMachine32, UninstallKey, applications);
        ReadUninstallKey(RegistryHiveKind.CurrentUser, UninstallKey, applications);

        foreach (var msix in await ReadMsixPackagesAsync(cancellationToken).ConfigureAwait(false))
        {
            applications.Add(msix);
        }

        return applications
            .GroupBy(a => $"{a.DisplayName}|{a.Version}|{a.Source}", StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private void ReadUninstallKey(RegistryHiveKind hive, string keyPath, List<InstalledApplication> target)
    {
        foreach (var subKey in _registry.GetSubKeys(hive, keyPath))
        {
            if (string.IsNullOrWhiteSpace(subKey.Name))
            {
                continue;
            }

            var values = _registry.GetValues(hive, subKey.FullPath)
                .Where(v => !string.IsNullOrEmpty(v.Name))
                .GroupBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Value, StringComparer.OrdinalIgnoreCase);

            if (!values.TryGetValue("DisplayName", out var displayName) || string.IsNullOrWhiteSpace(displayName))
            {
                continue;
            }

            values.TryGetValue("SystemComponent", out var systemComponent);
            var isSystemComponent = systemComponent == "1";

            values.TryGetValue("EstimatedSize", out var estimatedSize);
            long? sizeBytes = null;
            if (long.TryParse(estimatedSize, NumberStyles.Integer, CultureInfo.InvariantCulture, out var kb) && kb > 0)
            {
                sizeBytes = kb * 1024;
            }

            values.TryGetValue("ParentKeyName", out var parentKey);
            if (!string.IsNullOrWhiteSpace(parentKey))
            {
                // Update packages are not standalone applications.
                continue;
            }

            values.TryGetValue("UninstallString", out var uninstallString);
            values.TryGetValue("QuietUninstallString", out var quietUninstall);
            values.TryGetValue("DisplayVersion", out var version);
            values.TryGetValue("Publisher", out var publisher);
            values.TryGetValue("InstallDate", out var installDate);
            values.TryGetValue("InstallLocation", out var installLocation);

            var productCode = ExtractProductCode(uninstallString);

            target.Add(new InstalledApplication
            {
                Id = $"{hive}:{subKey.FullPath}",
                DisplayName = displayName.Trim(),
                Publisher = publisher,
                Version = version,
                InstallDate = installDate,
                InstallLocation = installLocation,
                EstimatedSizeBytes = sizeBytes,
                UninstallString = uninstallString,
                QuietUninstallString = quietUninstall,
                Source = hive switch
                {
                    RegistryHiveKind.CurrentUser => "Registry (user)",
                    RegistryHiveKind.LocalMachine32 => "Registry (32-bit)",
                    _ => "Registry",
                },
                RegistryKeyPath = subKey.FullPath,
                ProductCode = productCode,
                IsSystemComponent = isSystemComponent,
            });
        }
    }

    private async Task<IReadOnlyList<InstalledApplication>> ReadMsixPackagesAsync(CancellationToken cancellationToken)
    {
        const string script = """
            $ErrorActionPreference = 'Stop'
            try {
                $packages = Get-AppxPackage -ErrorAction Stop |
                    Where-Object { -not $_.IsFramework -and $_.SignatureKind -ne 'System' } |
                    Select-Object Name, PublisherDisplayName, Version, InstallLocation, PackageFullName, Publisher
                @($packages) | ConvertTo-Json -Compress -Depth 3
            } catch {
                '[]'
            }
            """;

        var result = await PowerShellHelper.RunAsync(_processRunner, script, 90, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.StandardOutput))
        {
            return Array.Empty<InstalledApplication>();
        }

        var applications = new List<InstalledApplication>();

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

                var name = GetString(element, "Name");
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                applications.Add(new InstalledApplication
                {
                    Id = "msix:" + (GetString(element, "PackageFullName") ?? name),
                    DisplayName = name,
                    Publisher = GetString(element, "PublisherDisplayName") ?? GetString(element, "Publisher"),
                    Version = GetString(element, "Version"),
                    InstallLocation = GetString(element, "InstallLocation"),
                    Source = "MSIX / Store",
                    IsMsix = true,
                });
            }
        }
        catch (JsonException)
        {
            return Array.Empty<InstalledApplication>();
        }

        return applications;
    }

    private static string? GetString(JsonElement element, string propertyName)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value.ValueKind switch
                {
                    JsonValueKind.String => property.Value.GetString(),
                    JsonValueKind.Number => property.Value.ToString(),
                    _ => null,
                };
            }
        }

        return null;
    }

    private static string? ExtractProductCode(string? uninstallString)
    {
        if (string.IsNullOrWhiteSpace(uninstallString))
        {
            return null;
        }

        const string marker = "msiexec";
        if (!uninstallString.Contains(marker, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var start = uninstallString.IndexOf('{', StringComparison.Ordinal);
        var end = uninstallString.IndexOf('}', StringComparison.Ordinal);
        return start >= 0 && end > start ? uninstallString[start..(end + 1)] : null;
    }
}
