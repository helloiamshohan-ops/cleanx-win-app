namespace CleanXWIN.Core.Rules;

using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>
/// The single declarative catalogue of cleaner rules and categories. Nothing else in the
/// application knows a deletion path: the engine only executes what a rule describes here.
/// Every rule is validated at construction time and an invalid catalogue fails fast.
/// </summary>
public sealed class CleanerRuleCatalog : ICleanupRuleProvider, ICategoryCatalog
{
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    private readonly List<CleanupRule> _rules;
    private readonly Dictionary<string, CleanupRule> _ruleIndex;
    private readonly List<CategoryDescriptor> _categories;

    public CleanerRuleCatalog()
    {
        _rules = BuildRules();
        _ruleIndex = _rules.ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase);
        _categories = BuildCategories();

        foreach (var rule in _rules)
        {
            var problems = rule.Validate();
            if (problems.Count > 0)
            {
                throw new InvalidOperationException(
                    $"Cleaner rule '{rule.Id}' is invalid: {string.Join(" ", problems)}");
            }

            foreach (var categoryId in new[] { rule.CategoryId })
            {
                if (!_categories.Any(c => string.Equals(c.Id, categoryId, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new InvalidOperationException(
                        $"Cleaner rule '{rule.Id}' targets unknown category '{categoryId}'.");
                }
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<CleanupRule> Rules => _rules;

    /// <inheritdoc />
    public CleanupRule? Find(string ruleId) => _ruleIndex.TryGetValue(ruleId, out var rule) ? rule : null;

    /// <inheritdoc />
    public IReadOnlyList<CleanupRule> ForCategory(string categoryId) =>
        _rules.Where(r => string.Equals(r.CategoryId, categoryId, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <inheritdoc />
    public IReadOnlyList<ScanCategory> CreateCategories() =>
        _categories
            .Where(c => !string.Equals(c.Group, "Privacy", StringComparison.OrdinalIgnoreCase))
            .Select(c => new ScanCategory
            {
                Id = c.Id,
                Title = c.Title,
                Description = c.Description,
                Group = c.Group,
                SafetyLevel = c.SafetyLevel,
                SelectedByDefault = c.SelectedByDefault,
                SpecialActionId = c.SpecialActionId,
            })
            .ToList();

    /// <inheritdoc />
    public IReadOnlyList<PrivacyCategory> CreatePrivacyCategories() =>
        _categories
            .Where(c => string.Equals(c.Group, "Privacy", StringComparison.OrdinalIgnoreCase))
            .Select(c => new PrivacyCategory
            {
                Id = c.Id,
                Title = c.Title,
                Impact = c.Description,
                Group = c.Group,
                RequiresBrowserClosed = c.RequiresBrowserClosed,
                IsSelectedByDefault = c.SelectedByDefault,
                IsImplemented = c.SpecialActionId != "unavailable",
                UnavailableReason = c.SpecialActionId == "unavailable" ? c.Description : null,
                SpecialActionId = c.SpecialActionId == "unavailable" ? null : c.SpecialActionId,
                Locations = new List<string>(),
            })
            .ToList();

    private static List<CategoryDescriptor> BuildCategories() => new()
    {
        new("user-temp", "User temporary files", "Temporary files created by your own applications under %TEMP%. Files modified in the last 24 hours are skipped.", "Windows", SafetyLevel.Safe, true),
        new("windows-temp", "Windows temporary files", "Temporary data under %WINDIR%\\Temp. Skipped while in use; nothing newer than 24 hours is touched.", "Windows", SafetyLevel.Safe, true),
        new("windows-logs", "Windows servicing logs", "Component servicing log files under %WINDIR%\\Logs\\CBS older than 7 days.", "Windows", SafetyLevel.Caution, true),
        new("wer", "Windows Error Reporting files", "Crash report archives and minidumps collected by Windows Error Reporting.", "Windows", SafetyLevel.Safe, true),
        new("crash-dumps", "Application crash dumps", "Dump files written to your user crash-dump folder.", "Windows", SafetyLevel.Safe, true),
        new("thumbnails", "Thumbnail and icon cache", "Explorer thumbnail and icon caches. Windows rebuilds them on demand.", "Windows", SafetyLevel.Caution, true),
        new("shader-cache", "DirectX shader cache", "Compiled GPU shader caches from DirectX, NVIDIA and AMD. Games recompile them on first launch.", "Windows", SafetyLevel.Safe, true),
        new("delivery-optimization", "Delivery Optimization cache", "Update payload cache used by Delivery Optimization. Windows re-downloads what it needs.", "Windows", SafetyLevel.Caution, true),
        new("windows-update", "Windows Update download cache", "Downloaded update payloads. Requires elevation and is excluded from scheduled cleanup while updates may be in progress.", "Windows", SafetyLevel.Caution, false),
        new("recycle-bin", "Recycle Bin", "Files you have deleted that still occupy disk space. Emptied through the Windows shell API.", "Windows", SafetyLevel.Caution, false, "recycle-bin"),
        new("installer-cache", "Downloaded installer cache", "Copies of installers your applications downloaded themselves. Repair operations may need them.", "Application", SafetyLevel.Caution, false),
        new("chrome-cache", "Google Chrome cache", "Chrome HTTP and code caches for every profile. Close Chrome first; locked files are skipped.", "Browser", SafetyLevel.Caution, true),
        new("edge-cache", "Microsoft Edge cache", "Edge HTTP and code caches for every profile. Close Edge first; locked files are skipped.", "Browser", SafetyLevel.Caution, true),
        new("firefox-cache", "Mozilla Firefox cache", "Firefox cache2 storage for every profile. Close Firefox first; locked files are skipped.", "Browser", SafetyLevel.Caution, true),

        new("privacy-recent", "Recent documents", "Shortcuts in your Recent folder that reveal which files you opened.", "Privacy", SafetyLevel.Caution, false),
        new("privacy-jumplists", "Jump lists", "Taskbar jump-list history stored per application.", "Privacy", SafetyLevel.Caution, false),
        new("privacy-runmru", "Run dialog history", "Commands typed into the Windows Run dialog (HKCU RunMRU). Backed up before removal.", "Privacy", SafetyLevel.Caution, false, "privacy-runmru"),
        new("privacy-clipboard", "Clipboard contents", "The current clipboard payload is cleared through the Windows clipboard API.", "Privacy", SafetyLevel.Caution, false, "privacy-clipboard"),
        new("privacy-dns", "DNS resolver cache", "Flushes the Windows DNS resolver cache with ipconfig /flushdns.", "Privacy", SafetyLevel.Safe, true, "privacy-dns"),
        new("privacy-credentials", "Cookies, sessions and saved logins", "Not supported by design: CleanX WIN never removes cookies, authentication tokens, saved passwords or payment data.", "Privacy", SafetyLevel.Risky, false, "unavailable"),
        new("privacy-activity", "Windows activity history", "Not supported: activity history is locked by the cloud-sync service while a user is signed in, so removing it reliably is not possible.", "Privacy", SafetyLevel.Risky, false, "unavailable"),
    };

    private static List<CleanupRule> BuildRules() => new()
    {
        new CleanupRule
        {
            Id = "user-temp",
            CategoryId = "user-temp",
            Name = "User temporary files",
            Description = "Temporary files older than 24 hours below %TEMP%.",
            LocationTemplates = new[] { "%TEMP%" },
            IncludePatterns = new[] { "*.tmp", "*.temp", "*.log", "*.dmp", "*.etl", "*.chk", "*.old", "*.bak", "*.part", "*.crdownload", "*.download" },
            MinimumAge = Day,
            SafetyLevel = SafetyLevel.Safe,
            RecurseSubdirectories = true,
        },
        new CleanupRule
        {
            Id = "windows-temp",
            CategoryId = "windows-temp",
            Name = "Windows temporary files",
            Description = "Temporary files older than 24 hours below %WINDIR%\\Temp.",
            LocationTemplates = new[] { "%WINDIR%\\Temp" },
            IncludePatterns = new[] { "*.tmp", "*.log", "*.dmp", "*.etl", "*.cab", "*.msi", "*.msp", "*.chk", "*.old", "*.bak" },
            ExcludedDirectoryNames = new[] { "Msi", "WindowsUpdate" },
            MinimumAge = Day,
            SafetyLevel = SafetyLevel.Safe,
            RequiresElevation = true,
        },
        new CleanupRule
        {
            Id = "windows-logs-cbs",
            CategoryId = "windows-logs",
            Name = "CBS servicing logs",
            Description = "Component servicing logs older than seven days.",
            LocationTemplates = new[] { "%WINDIR%\\Logs\\CBS" },
            IncludePatterns = new[] { "*.log", "*.cab", "*.persist" },
            MinimumAge = TimeSpan.FromDays(7),
            SafetyLevel = SafetyLevel.Caution,
            RecurseSubdirectories = false,
            RequiresElevation = true,
        },
        new CleanupRule
        {
            Id = "wer-local",
            CategoryId = "wer",
            Name = "Windows Error Reporting (user)",
            Description = "Report archives and dumps in the user WER store.",
            LocationTemplates = new[] { "%LOCALAPPDATA%\\Microsoft\\Windows\\WER", "%LOCALAPPDATA%\\Microsoft\\Windows\\WER\\ReportArchive", "%LOCALAPPDATA%\\Microsoft\\Windows\\WER\\ReportQueue", "%LOCALAPPDATA%\\Microsoft\\Windows\\WER\\Temp" },
            IncludePatterns = new[] { "*.dmp", "*.wer", "*.mdmp", "*.log", "*.txt" },
            MinimumAge = Day,
            SafetyLevel = SafetyLevel.Safe,
        },
        new CleanupRule
        {
            Id = "crash-dumps-user",
            CategoryId = "crash-dumps",
            Name = "User crash dumps",
            Description = "Application dump files written below %LOCALAPPDATA%\\CrashDumps.",
            LocationTemplates = new[] { "%LOCALAPPDATA%\\CrashDumps" },
            IncludePatterns = new[] { "*.dmp" },
            MinimumAge = Day,
            SafetyLevel = SafetyLevel.Safe,
            RecurseSubdirectories = false,
        },
        new CleanupRule
        {
            Id = "thumbnails-explorer",
            CategoryId = "thumbnails",
            Name = "Explorer thumbnail cache",
            Description = "Thumbnail and icon cache databases; recreated by Explorer on demand.",
            LocationTemplates = new[] { "%LOCALAPPDATA%\\Microsoft\\Windows\\Explorer" },
            IncludePatterns = new[] { "thumbcache_*.db", "iconcache_*.db" },
            MinimumAge = TimeSpan.Zero,
            SafetyLevel = SafetyLevel.Caution,
            RecurseSubdirectories = false,
            RequiresInteractiveApproval = true,
        },
        new CleanupRule
        {
            Id = "shader-cache-directx",
            CategoryId = "shader-cache",
            Name = "DirectX shader cache",
            Description = "Hashed shader blobs stored below %LOCALAPPDATA%\\D3DSCache.",
            LocationTemplates = new[] { "%LOCALAPPDATA%\\D3DSCache" },
            IncludePatterns = new[] { "*" },
            AllowedExtensions = new[] { string.Empty },
            MinimumAge = Day,
            SafetyLevel = SafetyLevel.Safe,
        },
        new CleanupRule
        {
            Id = "shader-cache-nvidia",
            CategoryId = "shader-cache",
            Name = "NVIDIA shader cache",
            Description = "NVIDIA DXCache blobs.",
            LocationTemplates = new[] { "%LOCALAPPDATA%\\NVIDIA\\DXCache", "%LOCALAPPDATA%\\NVIDIA\\GLCache" },
            IncludePatterns = new[] { "*" },
            AllowedExtensions = new[] { string.Empty },
            MinimumAge = Day,
            SafetyLevel = SafetyLevel.Safe,
        },
        new CleanupRule
        {
            Id = "shader-cache-amd",
            CategoryId = "shader-cache",
            Name = "AMD shader cache",
            Description = "AMD shader cache blobs.",
            LocationTemplates = new[] { "%LOCALAPPDATA%\\AMD\\DxCache", "%LOCALAPPDATA%\\AMD\\DxcCache" },
            IncludePatterns = new[] { "*" },
            AllowedExtensions = new[] { string.Empty },
            MinimumAge = Day,
            SafetyLevel = SafetyLevel.Safe,
        },
        new CleanupRule
        {
            Id = "delivery-optimization",
            CategoryId = "delivery-optimization",
            Name = "Delivery Optimization cache",
            Description = "Delivery Optimization payload cache.",
            LocationTemplates = new[] { "%WINDIR%\\SoftwareDistribution\\DeliveryOptimization", "%WINDIR%\\ServiceProfiles\\NetworkService\\AppData\\Local\\Microsoft\\Windows\\DeliveryOptimization" },
            IncludePatterns = new[] { "*" },
            AllowedExtensions = new[] { string.Empty },
            MinimumAge = Day,
            SafetyLevel = SafetyLevel.Caution,
            RequiresElevation = true,
        },
        new CleanupRule
        {
            Id = "windows-update-download",
            CategoryId = "windows-update",
            Name = "Windows Update downloads",
            Description = "Downloaded update payloads in the SoftwareDistribution download store.",
            LocationTemplates = new[] { "%WINDIR%\\SoftwareDistribution\\Download" },
            IncludePatterns = new[] { "*" },
            AllowedExtensions = new[] { string.Empty, ".cab", ".msu", ".tmp", ".bin", ".etl", ".xml", ".mum", ".manifest" },
            MinimumAge = TimeSpan.FromDays(3),
            SafetyLevel = SafetyLevel.Caution,
            RequiresElevation = true,
            RequiresInteractiveApproval = true,
            IsEnabledByDefault = false,
        },
        new CleanupRule
        {
            Id = "installer-cache-downloaded",
            CategoryId = "installer-cache",
            Name = "Downloaded installers",
            Description = "Installers that applications downloaded below %LOCALAPPDATA%\\Downloaded Installations.",
            LocationTemplates = new[] { "%LOCALAPPDATA%\\Downloaded Installations" },
            IncludePatterns = new[] { "*.msi", "*.msp", "*.log" },
            MinimumAge = TimeSpan.FromDays(30),
            SafetyLevel = SafetyLevel.Caution,
            IsEnabledByDefault = false,
        },
        new CleanupRule
        {
            Id = "chrome-cache",
            CategoryId = "chrome-cache",
            Name = "Chrome profile caches",
            Description = "HTTP, code and GPU caches for every Chrome profile. Cookies and sessions are never touched.",
            LocationTemplates = new[]
            {
                "%LOCALAPPDATA%\\Google\\Chrome\\User Data\\*\\Cache",
                "%LOCALAPPDATA%\\Google\\Chrome\\User Data\\*\\Code Cache",
                "%LOCALAPPDATA%\\Google\\Chrome\\User Data\\*\\GPUCache",
                "%LOCALAPPDATA%\\Google\\Chrome\\User Data\\*\\Service Worker\\ScriptCache",
            },
            IncludePatterns = new[] { "*" },
            AllowedExtensions = new[] { string.Empty, ".tmp", ".ldb" },
            ExcludedFileNames = new[] { "Cookies", "Cookies-journal", "Login Data", "Web Data", "Preferences" },
            MinimumAge = Day,
            SafetyLevel = SafetyLevel.Caution,
        },
        new CleanupRule
        {
            Id = "edge-cache",
            CategoryId = "edge-cache",
            Name = "Edge profile caches",
            Description = "HTTP, code and GPU caches for every Edge profile. Cookies and sessions are never touched.",
            LocationTemplates = new[]
            {
                "%LOCALAPPDATA%\\Microsoft\\Edge\\User Data\\*\\Cache",
                "%LOCALAPPDATA%\\Microsoft\\Edge\\User Data\\*\\Code Cache",
                "%LOCALAPPDATA%\\Microsoft\\Edge\\User Data\\*\\GPUCache",
                "%LOCALAPPDATA%\\Microsoft\\Edge\\User Data\\*\\Service Worker\\ScriptCache",
            },
            IncludePatterns = new[] { "*" },
            AllowedExtensions = new[] { string.Empty, ".tmp", ".ldb" },
            ExcludedFileNames = new[] { "Cookies", "Cookies-journal", "Login Data", "Web Data", "Preferences" },
            MinimumAge = Day,
            SafetyLevel = SafetyLevel.Caution,
        },
        new CleanupRule
        {
            Id = "firefox-cache",
            CategoryId = "firefox-cache",
            Name = "Firefox profile caches",
            Description = "cache2 storage for every Firefox profile. Only cache2 is targeted; profile databases are never touched.",
            LocationTemplates = new[] { "%LOCALAPPDATA%\\Mozilla\\Firefox\\Profiles\\*\\cache2" },
            IncludePatterns = new[] { "*" },
            AllowedExtensions = new[] { string.Empty },
            MinimumAge = Day,
            SafetyLevel = SafetyLevel.Caution,
        },
        new CleanupRule
        {
            Id = "privacy-recent-items",
            CategoryId = "privacy-recent",
            Name = "Recent document shortcuts",
            Description = "Shortcut files in your Recent folder.",
            LocationTemplates = new[] { "%APPDATA%\\Microsoft\\Windows\\Recent" },
            IncludePatterns = new[] { "*.lnk", "*.url" },
            ExcludedDirectoryNames = new[] { "AutomaticDestinations", "CustomDestinations" },
            MinimumAge = TimeSpan.Zero,
            SafetyLevel = SafetyLevel.Caution,
            RecurseSubdirectories = false,
            RequiresInteractiveApproval = true,
        },
        new CleanupRule
        {
            Id = "privacy-jump-lists",
            CategoryId = "privacy-jumplists",
            Name = "Jump list files",
            Description = "Automatic and custom jump-list databases.",
            LocationTemplates = new[]
            {
                "%APPDATA%\\Microsoft\\Windows\\Recent\\AutomaticDestinations",
                "%APPDATA%\\Microsoft\\Windows\\Recent\\CustomDestinations",
            },
            IncludePatterns = new[] { "*.automaticDestinations-ms", "*.customDestinations-ms" },
            MinimumAge = TimeSpan.Zero,
            SafetyLevel = SafetyLevel.Caution,
            RecurseSubdirectories = false,
            RequiresInteractiveApproval = true,
        },
    };

    private sealed record CategoryDescriptor(
        string Id,
        string Title,
        string Description,
        string Group,
        SafetyLevel SafetyLevel,
        bool SelectedByDefault,
        string? SpecialActionId = null,
        bool RequiresBrowserClosed = false);
}
