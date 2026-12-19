namespace CleanXWIN.UnitTests;

using CleanXWIN.Core.Paths;
using CleanXWIN.Core.Rules;
using CleanXWIN.Domain.Models;
using CleanXWIN.Shared;
using Xunit;

public sealed class PathRulesTests
{
    [Theory]
    [InlineData(@"C:\Temp\a.tmp", @"C:\Temp", true)]
    [InlineData(@"C:\Temp", @"C:\Temp", true)]
    [InlineData(@"C:\Temp2\a.tmp", @"C:\Temp", false)]
    [InlineData(@"C:\Temp\sub\deep\a.tmp", @"C:\Temp", true)]
    [InlineData(@"D:\Temp\a.tmp", @"C:\Temp", false)]
    public void IsUnder_RespectsSeparatorBoundaries(string candidate, string root, bool expected) =>
        Assert.Equal(expected, PathRules.IsUnder(candidate, root));

    [Theory]
    [InlineData(@"C:\", 0)]
    [InlineData(@"C:\Temp", 1)]
    [InlineData(@"C:\Temp\a\b", 3)]
    public void Depth_CountsSegments(string path, int expected) =>
        Assert.Equal(expected, PathRules.Depth(path));

    [Theory]
    [InlineData(@"C:\Temp\..\Windows", true)]
    [InlineData(@"C:\Temp\file.tmp", false)]
    public void ContainsTraversal_DetectsParentSegments(string path, bool expected) =>
        Assert.Equal(expected, PathRules.ContainsTraversal(path));

    [Fact]
    public void TrimTrailingSeparator_RemovesSeparators()
    {
        Assert.Equal(@"C:\Temp", PathRules.TrimTrailingSeparator(@"C:\Temp\"));

        // A bare drive root loses its separator, which keeps IsUnder's boundary check correct.
        Assert.Equal(@"C:", PathRules.TrimTrailingSeparator(@"C:\"));
    }

    [Theory]
    [InlineData(@"C:\Temp", @"C:\", true)]
    [InlineData(@"C:\", @"C:\", true)]
    [InlineData(@"D:\Temp", @"C:\", false)]
    [InlineData(@"C:\Temp", @"C:\Temp\Sub", false)]
    public void IsUnder_HandlesDriveRoots(string candidate, string root, bool expected) =>
        Assert.Equal(expected, PathRules.IsUnder(candidate, root));
}

public sealed class GlobMatcherTests
{
    [Theory]
    [InlineData("thumbcache_32.db", "thumbcache_*.db", true)]
    [InlineData("iconcache_256.db", "thumbcache_*.db", false)]
    [InlineData("f_00000a", "*", true)]
    [InlineData("data_0", "data_?", true)]
    [InlineData("data_10", "data_?", false)]
    [InlineData("LOG.TXT", "*.txt", true)]
    public void IsMatch_HandlesWildcards(string fileName, string pattern, bool expected) =>
        Assert.Equal(expected, GlobMatcher.IsMatch(fileName, pattern));

    [Fact]
    public void DeriveExtensions_IgnoresWildcardTails()
    {
        var extensions = GlobMatcher.DeriveExtensions(new[] { "*.tmp", "*.log", "*", "name.*" });
        Assert.Equal(new[] { ".tmp", ".log" }, extensions);
    }
}

public sealed class HumanizeTests
{
    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(512, "512 B")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(1048576, "1 MB")]
    public void Bytes_UsesBinaryUnits(long bytes, string expected) =>
        Assert.Equal(expected, Humanize.Bytes(bytes));

    [Fact]
    public void Relative_ReturnsNeverForNull() => Assert.Equal("Never", Humanize.Relative(null));
}

public sealed class RuleCatalogueTests
{
    private readonly CleanerRuleCatalog _catalog = new();

    [Fact]
    public void EveryRuleIsStructurallyValid()
    {
        foreach (var rule in _catalog.Rules)
        {
            var problems = rule.Validate();
            Assert.True(problems.Count == 0, $"Rule {rule.Id} is invalid: {string.Join(" ", problems)}");
        }
    }

    [Fact]
    public void NoRuleIsRiskyAndEnabledByDefault()
    {
        Assert.DoesNotContain(_catalog.Rules, r => r.SafetyLevel == SafetyLevel.Risky && r.IsEnabledByDefault);
    }

    [Fact]
    public void EveryRuleDeclaresARecoveryPolicy()
    {
        Assert.All(_catalog.Rules, rule => Assert.Contains(rule.RecoveryPolicy, new[] { "Quarantine", "Informational" }));
    }

    [Fact]
    public void EveryRuleAllowsOnlySpecificExtensionsOrPatterns()
    {
        foreach (var rule in _catalog.Rules)
        {
            var hasPatterns = rule.IncludePatterns.Count > 0;
            var hasExtensions = rule.EffectiveExtensions().Count > 0;
            Assert.True(hasPatterns || hasExtensions, $"Rule {rule.Id} has no file-type restriction and is therefore unsafe.");
        }
    }

    [Fact]
    public void RulesNeverTargetUserDocumentFolders()
    {
        foreach (var rule in _catalog.Rules)
        {
            foreach (var template in rule.LocationTemplates)
            {
                var lowered = template.ToLowerInvariant();
                Assert.DoesNotContain("\\documents", lowered);
                Assert.DoesNotContain("\\desktop", lowered);
                Assert.DoesNotContain("\\pictures", lowered);
                Assert.DoesNotContain("\\downloads\\personal", lowered);
            }
        }
    }

    [Fact]
    public void CategoriesCoverWindowsApplicationAndBrowserGroups()
    {
        var categories = _catalog.CreateCategories();
        Assert.Contains(categories, c => c.Group == "Windows");
        Assert.Contains(categories, c => c.Group == "Browser");
        Assert.Contains(categories, c => c.Group == "Application");
        Assert.DoesNotContain(categories, c => c.Group == "Privacy");
    }

    [Fact]
    public void PrivacyCatalogueNeverOffersCredentialsAsImplemented()
    {
        var privacy = _catalog.CreatePrivacyCategories();
        var credentials = privacy.First(p => p.Id == "privacy-credentials");
        Assert.False(credentials.IsImplemented);
        Assert.NotNull(credentials.UnavailableReason);
    }

    [Fact]
    public void RuleLookupIsCaseInsensitive() => Assert.NotNull(_catalog.Find("USER-TEMP"));
}
