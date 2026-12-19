namespace CleanXWIN.Modules.Startup;

using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>An actionable observation about the startup inventory.</summary>
public sealed class StartupInsight
{
    public string Title { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;
    public FindingSeverity Severity { get; init; } = FindingSeverity.Informational;
    public List<string> RelatedEntryIds { get; init; } = new();
    public bool RequiresReview { get; init; } = true;
}

/// <summary>Summary of the startup inventory plus non-destructive advice.</summary>
public sealed class StartupReport
{
    public IReadOnlyList<StartupEntry> Entries { get; init; } = Array.Empty<StartupEntry>();
    public List<StartupInsight> Insights { get; } = new();
    public int EnabledCount => Entries.Count(e => e.IsEnabled);
    public int DisabledCount => Entries.Count(e => !e.IsEnabled);
    public int RequiresReviewCount => Entries.Count(e => e.RequiresReview);
}

/// <summary>
/// Analyses startup entries. It never changes anything: the UI decides what to toggle, and the
/// inventory service performs the reversible change.
/// </summary>
public sealed class StartupAnalysisService
{
    private static readonly string[] UpdateTokens = { "update", "updater", "upgrade" };

    private readonly IStartupInventoryService _inventory;

    public StartupAnalysisService(IStartupInventoryService inventory)
    {
        _inventory = inventory ?? throw new ArgumentNullException(nameof(inventory));
    }

    /// <summary>Builds the report for the current machine.</summary>
    public async Task<StartupReport> AnalyzeAsync(CancellationToken cancellationToken = default)
    {
        var entries = await _inventory.GetEntriesAsync(cancellationToken).ConfigureAwait(false);
        var report = new StartupReport { Entries = entries };

        foreach (var group in entries.Where(e => !string.IsNullOrWhiteSpace(e.Command))
                     .GroupBy(e => e.Command, StringComparer.OrdinalIgnoreCase)
                     .Where(g => g.Count() > 1))
        {
            report.Insights.Add(new StartupInsight
            {
                Title = "Duplicate startup command",
                Detail = $"{group.Count()} entries launch the same command. Keeping one copy is usually enough.",
                Severity = FindingSeverity.Low,
                RelatedEntryIds = group.Select(e => e.Id).ToList(),
            });
        }

        foreach (var entry in entries.Where(e => e.RequiresReview && e.ReviewReason is not null))
        {
            report.Insights.Add(new StartupInsight
            {
                Title = "Needs review: " + entry.Name,
                Detail = entry.ReviewReason!,
                Severity = FindingSeverity.Medium,
                RelatedEntryIds = new List<string> { entry.Id },
            });
        }

        var updaters = entries.Where(e => UpdateTokens.Any(t => e.Name.Contains(t, StringComparison.OrdinalIgnoreCase))).ToList();
        if (updaters.Count > 0)
        {
            report.Insights.Add(new StartupInsight
            {
                Title = "Updater entries detected",
                Detail = $"{updaters.Count} entr(y/ies) look like software updaters. Disabling them slows down security updates for those applications.",
                Severity = FindingSeverity.Informational,
                RelatedEntryIds = updaters.Select(e => e.Id).ToList(),
            });
        }

        if (report.EnabledCount > 15)
        {
            report.Insights.Add(new StartupInsight
            {
                Title = "Many startup entries",
                Detail = $"{report.EnabledCount} entries run at sign-in. Windows handles this reasonably well, but reviewing rarely used applications can shorten sign-in time.",
                Severity = FindingSeverity.Low,
            });
        }

        if (report.Insights.Count == 0)
        {
            report.Insights.Add(new StartupInsight
            {
                Title = "No issues detected",
                Detail = "The startup inventory looks consistent. Nothing is changed unless you toggle an entry.",
                Severity = FindingSeverity.Informational,
                RequiresReview = false,
            });
        }

        return report;
    }
}
