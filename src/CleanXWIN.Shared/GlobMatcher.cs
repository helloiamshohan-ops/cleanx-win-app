namespace CleanXWIN.Shared;

using System.Text.RegularExpressions;

/// <summary>
/// Minimal, allocation-friendly glob matcher supporting <c>*</c> and <c>?</c>.
/// A pattern without a wildcard matches an exact file name.
/// </summary>
public static class GlobMatcher
{
    private static readonly Dictionary<string, Regex> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Lock Gate = new();

    /// <summary>Returns true when <paramref name="fileName"/> matches the glob <paramref name="pattern"/>.</summary>
    public static bool IsMatch(string fileName, string pattern)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return false;
        }

        if (pattern == "*")
        {
            return true;
        }

        var regex = GetRegex(pattern);
        return regex.IsMatch(fileName);
    }

    /// <summary>Returns true when any pattern matches.</summary>
    public static bool IsMatchAny(string fileName, IReadOnlyList<string> patterns)
    {
        if (patterns.Count == 0)
        {
            return true;
        }

        foreach (var pattern in patterns)
        {
            if (IsMatch(fileName, pattern))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Derives the set of literal extensions from a pattern list. Patterns that are
    /// pure wildcards (such as <c>*</c>) contribute nothing, which forces callers to
    /// be explicit about what they are allowed to remove.
    /// </summary>
    public static IReadOnlyList<string> DeriveExtensions(IReadOnlyList<string> patterns)
    {
        var results = new List<string>();
        foreach (var pattern in patterns)
        {
            if (string.IsNullOrWhiteSpace(pattern))
            {
                continue;
            }

            var index = pattern.LastIndexOf('.');
            if (index < 0 || index == pattern.Length - 1)
            {
                continue;
            }

            var tail = pattern[(index + 1)..];
            if (tail.IndexOf('*') >= 0 || tail.IndexOf('?') >= 0)
            {
                continue;
            }

            var extension = "." + tail.Trim();
            if (!results.Contains(extension, StringComparer.OrdinalIgnoreCase))
            {
                results.Add(extension);
            }
        }

        return results;
    }

    private static Regex GetRegex(string pattern)
    {
        lock (Gate)
        {
            if (Cache.TryGetValue(pattern, out var cached))
            {
                return cached;
            }

            var escaped = Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".");
            var regex = new Regex("^" + escaped + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            Cache[pattern] = regex;
            return regex;
        }
    }
}
