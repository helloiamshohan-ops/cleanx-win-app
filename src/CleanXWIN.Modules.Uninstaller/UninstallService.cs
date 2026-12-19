namespace CleanXWIN.Modules.Uninstaller;

using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>
/// Uninstallation always goes through the command Windows itself registered for the product.
/// Leftover analysis is read-only and every candidate must be reviewed by the user; shared
/// dependencies and program directories are never force-deleted.
/// </summary>
public sealed class UninstallService : IUninstallService
{
    private static readonly string[] LeftoverIconExtensions = { ".exe", ".dll", ".sys" };

    private readonly IProcessRunner _processRunner;
    private readonly IFileSystem _fileSystem;
    private readonly IApplicationInventoryService _inventory;
    private readonly IAuditLogger _audit;
    private readonly IPlatformInfo _platform;

    public UninstallService(
        IProcessRunner processRunner,
        IFileSystem fileSystem,
        IApplicationInventoryService inventory,
        IAuditLogger audit,
        IPlatformInfo platform)
    {
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _platform = platform ?? throw new ArgumentNullException(nameof(platform));
    }

    /// <inheritdoc />
    public async Task<UninstallOutcome> UninstallAsync(UninstallRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var application = request.Application;

        if (!request.UserConfirmed)
        {
            return new UninstallOutcome { Started = false, Message = "Uninstallation requires explicit confirmation." };
        }

        var command = request.Silent && !string.IsNullOrWhiteSpace(application.QuietUninstallString)
            ? application.QuietUninstallString
            : application.UninstallString;

        if (string.IsNullOrWhiteSpace(command))
        {
            return new UninstallOutcome
            {
                Started = false,
                Message = "This entry has no registered uninstall command. Windows cannot remove it automatically.",
            };
        }

        var (fileName, arguments, error) = BuildCommand(command, request.Silent);
        if (fileName is null)
        {
            await _audit.LogAsync(new AuditEntry
            {
                Area = "Uninstaller",
                Action = "Uninstall",
                Subject = application.DisplayName,
                Outcome = "Blocked",
                Detail = error,
            }, cancellationToken).ConfigureAwait(false);

            return new UninstallOutcome { Started = false, Message = error ?? "The uninstall command is not supported." };
        }

        var launched = _processRunner.Launch(fileName, arguments, out var launchError);

        await _audit.LogAsync(new AuditEntry
        {
            Area = "Uninstaller",
            Action = "Uninstall",
            Subject = application.DisplayName,
            Outcome = launched ? "Started" : "Failed",
            Detail = launched ? $"{fileName} {arguments}" : launchError,
        }, cancellationToken).ConfigureAwait(false);

        if (!launched)
        {
            return new UninstallOutcome { Started = false, Message = launchError ?? "The uninstaller could not be started." };
        }

        var outcome = new UninstallOutcome
        {
            Started = true,
            Message = "The uninstaller was started. Complete it in its own window, then review the leftovers below.",
        };

        outcome.Leftovers.AddRange(await FindLeftoversAsync(application, cancellationToken).ConfigureAwait(false));
        return outcome;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<LeftoverCandidate>> FindLeftoversAsync(
        InstalledApplication application,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(application);

        var candidates = new List<LeftoverCandidate>();
        var tokens = BuildTokens(application.DisplayName);

        if (tokens.Count == 0)
        {
            return candidates;
        }

        foreach (var (rootKey, label) in new[]
                 {
                     ("LOCALAPPDATA", "Local application data"),
                     ("APPDATA", "Roaming application data"),
                 })
        {
            var root = _platform.GetKnownFolder(rootKey);
            if (string.IsNullOrWhiteSpace(root) || !_fileSystem.DirectoryExists(root))
            {
                continue;
            }

            foreach (var directory in _fileSystem.EnumerateDirectories(root, false, null, null, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var leaf = Path.GetFileName(directory);
                if (!MatchesToken(leaf, tokens))
                {
                    continue;
                }

                candidates.Add(new LeftoverCandidate
                {
                    Kind = "Folder",
                    Path = directory,
                    SizeBytes = MeasureDirectory(directory, cancellationToken),
                    Explanation = $"{label} folder whose name matches the product. Review the contents before removing it.",
                    Severity = FindingSeverity.Low,
                    IsSelectedByDefault = false,
                });
            }
        }

        var installLocation = application.InstallLocation?.Trim('"');
        if (!string.IsNullOrWhiteSpace(installLocation)
            && _fileSystem.DirectoryExists(installLocation)
            && DirectoryIsEmpty(installLocation))
        {
            candidates.Add(new LeftoverCandidate
            {
                Kind = "Folder",
                Path = installLocation,
                SizeBytes = 0,
                Explanation = "The registered installation folder still exists but is empty.",
                Severity = FindingSeverity.Informational,
                IsSelectedByDefault = false,
            });
        }

        var stillInstalled = await _inventory.GetInstalledApplicationsAsync(cancellationToken).ConfigureAwait(false);
        var remaining = stillInstalled.FirstOrDefault(a =>
            string.Equals(a.DisplayName, application.DisplayName, StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.RegistryKeyPath, application.RegistryKeyPath, StringComparison.OrdinalIgnoreCase));

        if (remaining is not null)
        {
            candidates.Add(new LeftoverCandidate
            {
                Kind = "Registry",
                Path = remaining.RegistryKeyPath ?? application.RegistryKeyPath ?? string.Empty,
                Explanation = "The uninstall registry entry is still present. If the uninstaller completed successfully this is a leftover reference.",
                Severity = FindingSeverity.Informational,
                IsSelectedByDefault = false,
            });
        }

        return candidates;
    }

    private static bool DirectoryIsEmpty(string path)
    {
        try
        {
            return !Directory.EnumerateFileSystemEntries(path).Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private long MeasureDirectory(string directory, CancellationToken cancellationToken)
    {
        long total = 0;
        try
        {
            foreach (var file in _fileSystem.EnumerateFiles(directory, true, null, null, cancellationToken))
            {
                try
                {
                    total += _fileSystem.GetFileSize(file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Skip unreadable files.
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }

        return total;
    }

    private static List<string> BuildTokens(string displayName)
    {
        var tokens = new List<string>();

        foreach (var raw in displayName.Split(new[] { ' ', '-', '_', '(', ')', ',', '.', '/' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var token = raw.Trim().ToLowerInvariant();
            if (token.Length < 3 || token is "the" or "for" or "and" or "pro" or "free" or "version" or "app" or "edition")
            {
                continue;
            }

            if (!tokens.Contains(token))
            {
                tokens.Add(token);
            }
        }

        // Require a reasonably specific name so generic words do not match unrelated folders.
        return tokens.Where(t => t.Length >= 4).ToList();
    }

    private static bool MatchesToken(string folderName, List<string> tokens)
    {
        var normalized = folderName.ToLowerInvariant();
        return tokens.Any(token => normalized.Contains(token, StringComparison.Ordinal));
    }

    /// <summary>
    /// Accepts only MSI product codes and existing local executables. Anything else (scripts,
    /// remote paths, shell verbs) is rejected so a tampered registry value cannot run arbitrary code.
    /// </summary>
    private (string? FileName, string Arguments, string? Error) BuildCommand(string uninstallString, bool silent)
    {
        var command = uninstallString.Trim();

        if (command.Contains("msiexec", StringComparison.OrdinalIgnoreCase))
        {
            var start = command.IndexOf('{', StringComparison.Ordinal);
            var end = command.IndexOf('}', StringComparison.Ordinal);

            if (start < 0 || end <= start)
            {
                return (null, string.Empty, "The MSI uninstall entry does not contain a valid product code.");
            }

            var productCode = command[start..(end + 1)];
            var msiexec = Path.Combine(Environment.SystemDirectory, "msiexec.exe");
            return (msiexec, $"/x {productCode}{(silent ? " /qn" : string.Empty)}", null);
        }

        string fileName;
        string arguments;

        if (command.StartsWith('"'))
        {
            var closing = command.IndexOf('"', 1);
            if (closing <= 1)
            {
                return (null, string.Empty, "The uninstall command is malformed.");
            }

            fileName = command[1..closing];
            arguments = command[(closing + 1)..].Trim();
        }
        else
        {
            var space = command.IndexOf(' ');
            fileName = space < 0 ? command : command[..space];
            arguments = space < 0 ? string.Empty : command[(space + 1)..].Trim();
        }

        var extension = Path.GetExtension(fileName);
        if (!LeftoverIconExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            return (null, string.Empty, $"Refusing to launch '{fileName}': only executable uninstallers are supported.");
        }

        if (!_fileSystem.FileExists(fileName))
        {
            return (null, string.Empty, "The registered uninstaller no longer exists on disk.");
        }

        return (fileName, arguments, null);
    }
}
