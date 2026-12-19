namespace CleanXWIN.Core.Paths;

/// <summary>Path comparison and normalisation helpers shared by the safety engine.</summary>
public static class PathRules
{
    private static readonly char[] Separators = { '\\', '/' };

    /// <summary>
    /// Removes trailing separators. A bare drive root such as <c>C:\</c> becomes <c>C:</c> so that
    /// <see cref="IsUnder"/> can compare it without a dangling separator.
    /// </summary>
    public static string TrimTrailingSeparator(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return path;
        }

        var trimmed = path.TrimEnd(Separators);
        return trimmed.Length == 0 ? path : trimmed;
    }

    /// <summary>True when <paramref name="candidate"/> is the same as, or below, <paramref name="root"/>.</summary>
    public static bool IsUnder(string candidate, string root)
    {
        if (string.IsNullOrWhiteSpace(candidate) || string.IsNullOrWhiteSpace(root))
        {
            return false;
        }

        var normalizedCandidate = TrimTrailingSeparator(candidate);
        var normalizedRoot = TrimTrailingSeparator(root);

        if (string.Equals(normalizedCandidate, normalizedRoot, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!normalizedCandidate.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Require a separator boundary so "C:\Temp2" is not treated as being under "C:\Temp".
        if (normalizedCandidate.Length <= normalizedRoot.Length)
        {
            return false;
        }

        var boundary = normalizedCandidate[normalizedRoot.Length];
        return boundary == '\\' || boundary == '/';
    }

    /// <summary>Number of path segments, ignoring the root. <c>C:\A\B</c> has depth 2.</summary>
    public static int Depth(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return 0;
        }

        var trimmed = TrimTrailingSeparator(path);
        var root = System.IO.Path.GetPathRoot(trimmed) ?? string.Empty;
        if (trimmed.Length <= root.Length)
        {
            return 0;
        }

        var remainder = trimmed[root.Length..];
        return remainder.Split(Separators, StringSplitOptions.RemoveEmptyEntries).Length;
    }

    /// <summary>True when the path is absolute and rooted on a drive or UNC share.</summary>
    public static bool IsAbsolute(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        return System.IO.Path.IsPathRooted(path) && (System.IO.Path.GetPathRoot(path)?.Length ?? 0) > 0;
    }

    /// <summary>True when the path contains a parent-directory traversal segment.</summary>
    public static bool ContainsTraversal(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        foreach (var segment in path.Split(Separators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == "..")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Parent directory of a file path, or null when there is none.</summary>
    public static string? ParentOf(string path)
    {
        try
        {
            return System.IO.Path.GetDirectoryName(path);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
