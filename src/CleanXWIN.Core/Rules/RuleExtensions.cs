namespace CleanXWIN.Core.Rules;

using CleanXWIN.Core.Paths;
using CleanXWIN.Domain.Models;
using CleanXWIN.Shared;

/// <summary>Helpers that interpret declarative <see cref="CleanupRule"/> metadata.</summary>
public static class RuleExtensions
{
    /// <summary>
    /// Effective extension allow-list for a rule: the explicit list when present,
    /// otherwise derived from literal extensions inside the include patterns.
    /// </summary>
    public static IReadOnlyList<string> EffectiveExtensions(this CleanupRule rule)
    {
        if (rule.AllowedExtensions.Count > 0)
        {
            return rule.AllowedExtensions;
        }

        return GlobMatcher.DeriveExtensions(rule.IncludePatterns);
    }

    /// <summary>True when the rule restricts file names through patterns.</summary>
    public static bool HasPatternRestriction(this CleanupRule rule) => rule.IncludePatterns.Count > 0;

    /// <summary>True when a file name is allowed by the rule's include patterns.</summary>
    public static bool IsFileAllowed(this CleanupRule rule, string fullPath)
    {
        var fileName = System.IO.Path.GetFileName(fullPath);
        if (fileName.Length == 0)
        {
            return false;
        }

        return !rule.HasPatternRestriction() || GlobMatcher.IsMatchAny(fileName, rule.IncludePatterns);
    }

    /// <summary>Structural validation used by the rule catalogue and by tests.</summary>
    public static IReadOnlyList<string> Validate(this CleanupRule rule)
    {
        var problems = new List<string>();

        if (string.IsNullOrWhiteSpace(rule.Id))
        {
            problems.Add("Rule id is required.");
        }

        if (string.IsNullOrWhiteSpace(rule.CategoryId))
        {
            problems.Add("Category id is required.");
        }

        if (string.IsNullOrWhiteSpace(rule.Name))
        {
            problems.Add("Rule name is required.");
        }

        if (rule.LocationTemplates.Count == 0)
        {
            problems.Add("At least one location template is required.");
        }

        foreach (var template in rule.LocationTemplates)
        {
            if (string.IsNullOrWhiteSpace(template))
            {
                problems.Add("Location template must not be empty.");
                continue;
            }

            // Templates either use environment variables or must be absolute paths.
            var usesVariable = template.Contains('%');
            if (!usesVariable && !PathRules.IsAbsolute(template))
            {
                problems.Add($"Location template '{template}' must be absolute or use environment variables.");
            }
        }

        // A rule that removes everything in a tree without any pattern restriction must declare
        // an explicit extension allow-list; otherwise it is considered unsafe by design.
        if (!rule.HasPatternRestriction() && rule.EffectiveExtensions().Count == 0)
        {
            problems.Add("A rule without include patterns must declare an explicit extension allow-list.");
        }

        if (rule.MinimumAge is { TotalDays: < 0 })
        {
            problems.Add("Minimum age must not be negative.");
        }

        if (rule.SafetyLevel == SafetyLevel.Risky && rule.IsEnabledByDefault)
        {
            problems.Add("Risky rules must not be enabled by default.");
        }

        if (rule.RecoveryPolicy is not ("Quarantine" or "Informational"))
        {
            problems.Add("Recovery policy must be 'Quarantine' or 'Informational'.");
        }

        return problems;
    }
}
