namespace CleanXWIN.Core.Paths;

using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Shared;

/// <summary>
/// Expands cleaner-rule location templates into concrete directories.
/// Supports <c>%ENVIRONMENT%</c> variables and at most a handful of wildcard segments
/// (for example <c>%LOCALAPPDATA%\Google\Chrome\User Data\*\Cache</c>).
/// Wildcards expand to existing directories only, never traverse reparse points, and the
/// number of expanded roots is capped so a rule can never explode into a broad scan.
/// </summary>
public sealed class TemplateExpander
{
    private const int MaxWildcardSegments = 3;
    private const int MaxRootsPerTemplate = 64;

    private readonly IFileSystem _fileSystem;
    private readonly IPlatformInfo _platform;
    private readonly List<string> _warnings = new();

    public TemplateExpander(IFileSystem fileSystem, IPlatformInfo platform)
    {
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _platform = platform ?? throw new ArgumentNullException(nameof(platform));
    }

    /// <summary>Non-fatal problems encountered during the last expansion.</summary>
    public IReadOnlyList<string> Warnings => _warnings;

    /// <summary>Expands a single template. Returns an empty list when the location does not exist.</summary>
    public IReadOnlyList<string> Expand(string template, CancellationToken cancellationToken = default)
    {
        _warnings.Clear();

        if (string.IsNullOrWhiteSpace(template))
        {
            return Array.Empty<string>();
        }

        string expanded;
        try
        {
            expanded = _platform.ExpandEnvironmentVariables(template);
        }
        catch (ArgumentException ex)
        {
            _warnings.Add($"Template '{template}' could not be expanded: {ex.Message}");
            return Array.Empty<string>();
        }

        if (string.IsNullOrWhiteSpace(expanded) || expanded.Contains('%'))
        {
            _warnings.Add($"Template '{template}' contains an unresolved environment variable.");
            return Array.Empty<string>();
        }

        if (!PathRules.IsAbsolute(expanded))
        {
            _warnings.Add($"Template '{template}' is not an absolute path after expansion.");
            return Array.Empty<string>();
        }

        var wildcardSegments = expanded.Split('\\', StringSplitOptions.RemoveEmptyEntries)
            .Count(s => s.Contains('*') || s.Contains('?'));

        if (wildcardSegments == 0)
        {
            var single = PathRules.TrimTrailingSeparator(expanded);
            return _fileSystem.DirectoryExists(single) ? new[] { single } : Array.Empty<string>();
        }

        if (wildcardSegments > MaxWildcardSegments)
        {
            _warnings.Add($"Template '{template}' uses too many wildcard segments.");
            return Array.Empty<string>();
        }

        var roots = ExpandWithWildcards(expanded, cancellationToken);
        return roots;
    }

    private IReadOnlyList<string> ExpandWithWildcards(string template, CancellationToken cancellationToken)
    {
        var segments = template.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return Array.Empty<string>();
        }

        // Rebuild the root ("C:" or "\\server\share").
        var current = new List<string>();
        var startIndex = 0;

        if (segments[0].EndsWith(':'))
        {
            current.Add(segments[0] + "\\");
            startIndex = 1;
        }
        else
        {
            current.Add("\\\\" + segments[0] + "\\" + segments[1]);
            startIndex = 2;
        }

        for (var i = startIndex; i < segments.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var segment = segments[i];
            var next = new List<string>();

            foreach (var prefix in current)
            {
                if (next.Count >= MaxRootsPerTemplate)
                {
                    break;
                }

                if (!segment.Contains('*') && !segment.Contains('?'))
                {
                    var candidate = prefix.TrimEnd('\\') + "\\" + segment;
                    if (_fileSystem.DirectoryExists(candidate))
                    {
                        next.Add(candidate);
                    }

                    continue;
                }

                IEnumerable<string> children;
                try
                {
                    children = _fileSystem.EnumerateDirectories(prefix, recurse: false, excludedDirectoryNames: null, onError: null, cancellationToken: cancellationToken);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _warnings.Add($"Cannot enumerate '{prefix}': {ex.Message}");
                    continue;
                }

                foreach (var child in children)
                {
                    if (next.Count >= MaxRootsPerTemplate)
                    {
                        break;
                    }

                    var leaf = System.IO.Path.GetFileName(child);
                    if (GlobMatcher.IsMatch(leaf, segment))
                    {
                        next.Add(child);
                    }
                }
            }

            current = next;
            if (current.Count == 0)
            {
                return Array.Empty<string>();
            }
        }

        return current.Select(PathRules.TrimTrailingSeparator).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
