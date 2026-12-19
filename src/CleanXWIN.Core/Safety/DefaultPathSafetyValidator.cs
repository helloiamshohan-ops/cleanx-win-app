namespace CleanXWIN.Core.Safety;

using CleanXWIN.Core.Paths;
using CleanXWIN.Core.Rules;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>
/// The single gate every destructive operation must pass. The validator combines structural
/// checks (absolute, canonical, non-traversal), location allow-listing (the rule must target the
/// folder), a hard protected-path list, whitelist honouring, reparse-point rejection, pattern
/// restriction and age rules. Enforcement is intentionally layered: failing any layer denies.
/// </summary>
public sealed class DefaultPathSafetyValidator : IPathSafetyValidator
{
    private static readonly HashSet<string> DangerousExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".sys", ".drv", ".ocx", ".cpl", ".msi", ".msp", ".mui", ".winmd", ".com", ".scr",
        ".ps1", ".bat", ".cmd", ".vbs", ".js", ".jse", ".wsf", ".hta", ".reg", ".cplx", ".lnk", ".url",
        ".db", ".sqlite", ".pfx", ".p12", ".key", ".kdbx", ".ost", ".pst",
    };

    private readonly IFileSystem _fileSystem;
    private readonly List<ProtectedRoot> _protectedRoots;
    private readonly List<string> _protectedRootPaths;
    private readonly List<ProtectedRoot> _allowedExceptions;

    public DefaultPathSafetyValidator(IFileSystem fileSystem, IPlatformInfo platform)
    {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        ArgumentNullException.ThrowIfNull(platform);

        _protectedRoots = BuildProtectedRoots(platform);
        _protectedRootPaths = _protectedRoots.Select(r => r.Path).ToList();
        _allowedExceptions = BuildAllowedExceptions(platform);
    }

    /// <inheritdoc />
    public IReadOnlyList<string> ProtectedRoots => _protectedRootPaths;

    /// <inheritdoc />
    public bool IsProtectedPath(string path) => FindProtection(path) is not null;

    /// <inheritdoc />
    public SafetyAssessment Validate(string path, SafetyContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // Layer 0: structural sanity.
        if (string.IsNullOrWhiteSpace(path))
        {
            return SafetyAssessment.Denied(string.Empty, SkipReason.ProtectedPath, "Empty path rejected.");
        }

        if (path.Length > 32000)
        {
            return SafetyAssessment.Denied(path, SkipReason.ProtectedPath, "Path exceeds the supported length.");
        }

        if (!PathRules.IsAbsolute(path))
        {
            return SafetyAssessment.Denied(path, SkipReason.ProtectedPath, "Only absolute paths may be cleaned.");
        }

        string canonical;
        try
        {
            canonical = PathRules.TrimTrailingSeparator(_fileSystem.GetFullPath(path));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return SafetyAssessment.Denied(path, SkipReason.ProtectedPath, "Path could not be canonicalised: " + ex.Message);
        }

        if (PathRules.Depth(canonical) < 2)
        {
            return SafetyAssessment.Denied(canonical, SkipReason.ProtectedPath, "Drive roots and top-level folders are never cleaned.");
        }

        // Layer 1: the path must live inside one of the folders this rule explicitly targets.
        var withinRuleLocation = false;
        foreach (var root in context.AllowedRoots)
        {
            if (!string.IsNullOrWhiteSpace(root) && PathRules.IsUnder(canonical, root))
            {
                withinRuleLocation = true;
                break;
            }
        }

        if (!withinRuleLocation)
        {
            return SafetyAssessment.Denied(
                canonical,
                SkipReason.Excluded,
                "Path is outside every folder declared by the cleaner rule.",
                "not-within-rule-location");
        }

        // Layer 2: hard protected locations. Explicit, narrowly scoped exceptions exist for
        // well-known caches that physically live inside Windows folders.
        var protection = FindProtection(canonical);
        if (protection is not null && !IsExplicitlyAllowed(canonical))
        {
            return SafetyAssessment.Denied(
                canonical,
                SkipReason.ProtectedPath,
                $"Path is inside the protected location '{protection}'.",
                "protected-path:" + protection);
        }

        // Layer 3: user whitelist always wins.
        foreach (var whitelisted in context.WhitelistedPaths)
        {
            if (!string.IsNullOrWhiteSpace(whitelisted) && PathRules.IsUnder(canonical, whitelisted))
            {
                return SafetyAssessment.Denied(
                    canonical,
                    SkipReason.Excluded,
                    "Path is covered by the user whitelist.",
                    "whitelisted");
            }
        }

        // Layer 4: file type restrictions.
        var extension = System.IO.Path.GetExtension(canonical);
        var effectiveExtensions = context.Rule.EffectiveExtensions();

        if (effectiveExtensions.Count > 0 && !effectiveExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            return SafetyAssessment.Denied(
                canonical,
                SkipReason.PatternNotAllowed,
                $"Extension '{extension}' is not allowed by rule '{context.Rule.Id}'.",
                "extension-not-allowed");
        }

        if (DangerousExtensions.Contains(extension) && !effectiveExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            return SafetyAssessment.Denied(
                canonical,
                SkipReason.PatternNotAllowed,
                $"Extension '{extension}' is treated as executable content and is never removed implicitly.",
                "executable-content");
        }

        if (!context.Rule.IsFileAllowed(canonical))
        {
            return SafetyAssessment.Denied(
                canonical,
                SkipReason.PatternNotAllowed,
                "File name does not match the rule include patterns.",
                "pattern-not-allowed");
        }

        // Layer 5: file system state - existence, reparse points and age.
        try
        {
            if (_fileSystem.DirectoryExists(canonical))
            {
                return SafetyAssessment.Denied(
                    canonical,
                    SkipReason.ProtectedPath,
                    "Directories are never removed by the cleaner engine; only files and quarantined folders are handled.",
                    "directory-target");
            }

            if (!_fileSystem.FileExists(canonical))
            {
                return SafetyAssessment.Denied(canonical, SkipReason.NotFound, "File no longer exists.", "not-found");
            }

            var attributes = _fileSystem.GetAttributes(canonical);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                return SafetyAssessment.Denied(
                    canonical,
                    SkipReason.ReparsePoint,
                    "Reparse points are never followed or removed.",
                    "reparse-point");
            }

            if ((attributes & FileAttributes.System) != 0 && context.Rule.SafetyLevel != SafetyLevel.Risky)
            {
                return SafetyAssessment.Denied(
                    canonical,
                    SkipReason.ProtectedPath,
                    "Files marked with the System attribute are not cleanable by this rule.",
                    "system-attribute");
            }

            if (context.Rule.MinimumAge is { } minimumAge)
            {
                var lastWrite = _fileSystem.GetLastWriteTimeUtc(canonical);
                if (lastWrite > context.NowUtc - minimumAge)
                {
                    return SafetyAssessment.Denied(
                        canonical,
                        SkipReason.TooNew,
                        $"File is newer than the rule minimum age of {minimumAge.TotalDays:0.#} days.",
                        "too-new");
                }
            }
        }
        catch (UnauthorizedAccessException)
        {
            return SafetyAssessment.Denied(canonical, SkipReason.AccessDenied, "Access denied reading file metadata.", "access-denied");
        }
        catch (IOException ex)
        {
            return SafetyAssessment.Denied(canonical, SkipReason.Locked, "File metadata could not be read: " + ex.Message, "io-error");
        }

        // Layer 6: automated runs must never touch categories that require interaction.
        if (context.IsAutomatedRun && (context.Rule.RequiresInteractiveApproval || context.Rule.SafetyLevel == SafetyLevel.Risky))
        {
            return SafetyAssessment.Denied(
                canonical,
                SkipReason.Excluded,
                "This rule requires interactive approval and is excluded from automated runs.",
                "interactive-only");
        }

        // Layer 7: authority.
        if (!context.UserAuthorized && !context.IsReadOnlyMeasurement && context.Rule.RecoveryPolicy != "Informational")
        {
            return SafetyAssessment.Denied(canonical, SkipReason.Excluded, "Cleanup requires explicit user authorization.", "not-authorized");
        }

        return SafetyAssessment.Allowed(canonical, context.Rule.Id);
    }

    private string? FindProtection(string canonicalPath)
    {
        foreach (var root in _protectedRoots)
        {
            if (PathRules.IsUnder(canonicalPath, root.Path))
            {
                return root.Path;
            }
        }

        return null;
    }

    private bool IsExplicitlyAllowed(string canonicalPath)
    {
        foreach (var exception in _allowedExceptions)
        {
            if (PathRules.IsUnder(canonicalPath, exception.Path))
            {
                return true;
            }
        }

        return false;
    }

    private static List<ProtectedRoot> BuildProtectedRoots(IPlatformInfo platform)
    {
        var roots = new List<ProtectedRoot>();

        void Add(string? key)
        {
            var path = KeyToPath(platform, key);
            if (!string.IsNullOrWhiteSpace(path))
            {
                roots.Add(new ProtectedRoot(PathRules.TrimTrailingSeparator(path)));
            }
        }

        Add("Windows");
        Add("System32");
        Add("SysWOW64");
        Add("WinSxS");
        Add("Servicing");
        Add("Assembly");
        Add("Fonts");
        Add("Boot");
        Add("ProgramFiles");
        Add("ProgramFilesX86");
        Add("ProgramData");

        var windows = KeyToPath(platform, "Windows");
        if (!string.IsNullOrWhiteSpace(windows))
        {
            var win = PathRules.TrimTrailingSeparator(windows);
            roots.Add(new ProtectedRoot(win + "\\System32\\config"));
            roots.Add(new ProtectedRoot(win + "\\System32\\drivers"));
            roots.Add(new ProtectedRoot(win + "\\System32\\WindowsPowerShell"));
            roots.Add(new ProtectedRoot(win + "\\Microsoft.NET"));
            roots.Add(new ProtectedRoot(win + "\\Globalization"));
        }

        // Personal data: never a cleaner target, regardless of the rule.
        var userProfile = KeyToPath(platform, "UserProfile");
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            var profile = PathRules.TrimTrailingSeparator(userProfile);
            foreach (var folder in new[]
                     {
                         "Documents", "Desktop", "Pictures", "Music", "Videos", "Downloads",
                         "OneDrive", "Saved Games", "Contacts", "Favorites", "Links", "Searches", "3D Objects",
                         ".ssh", ".gnupg", ".aws", ".azure", ".docker", ".kube",
                     })
            {
                roots.Add(new ProtectedRoot(profile + "\\" + folder));
            }

            roots.Add(new ProtectedRoot(profile + "\\AppData\\Local\\Programs"));
            roots.Add(new ProtectedRoot(profile + "\\AppData\\Local\\Packages"));
        }

        var roaming = KeyToPath(platform, "RoamingAppData");
        if (!string.IsNullOrWhiteSpace(roaming))
        {
            // Roaming profiles hold application settings and credential stores.
            roots.Add(new ProtectedRoot(PathRules.TrimTrailingSeparator(roaming)));
        }

        return roots;
    }

    private static List<ProtectedRoot> BuildAllowedExceptions(IPlatformInfo platform)
    {
        var exceptions = new List<ProtectedRoot>();

        void AddUnder(string? key, string suffix)
        {
            var basePath = KeyToPath(platform, key);
            if (!string.IsNullOrWhiteSpace(basePath))
            {
                exceptions.Add(new ProtectedRoot(PathRules.TrimTrailingSeparator(basePath) + suffix));
            }
        }

        // Caches that physically live below %WINDIR% but are explicitly supported categories.
        AddUnder("Windows", "\\Temp");
        AddUnder("Windows", "\\Prefetch");
        AddUnder("Windows", "\\SoftwareDistribution\\Download");
        AddUnder("Windows", "\\SoftwareDistribution\\DeliveryOptimization");
        AddUnder("Windows", "\\Logs\\CBS");
        AddUnder("Windows", "\\LiveKernelReports");
        AddUnder("Windows", "\\Minidump");

        return exceptions;
    }

    private static string? KeyToPath(IPlatformInfo platform, string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        var value = platform.GetKnownFolder(key);
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private sealed record ProtectedRoot(string Path)
    {
        public override string ToString() => Path;
    }
}
