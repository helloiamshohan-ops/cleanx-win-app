namespace CleanXWIN.Modules.Optimizer;

using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using CleanXWIN.Shared;

/// <summary>
/// Turns the measured optimizer report into prioritised, explained recommendations. It never
/// claims a performance gain and never proposes disabling security or update services.
/// </summary>
public sealed class OptimizerRecommendationService
{
    private readonly ISystemOptimizerService _optimizer;

    public OptimizerRecommendationService(ISystemOptimizerService optimizer)
    {
        _optimizer = optimizer ?? throw new ArgumentNullException(nameof(optimizer));
    }

    /// <summary>Recommendation with a full explanation and reversal path.</summary>
    public sealed class Recommendation
    {
        public string Title { get; init; } = string.Empty;
        public string Why { get; init; } = string.Empty;
        public string SideEffects { get; init; } = string.Empty;
        public string HowToReverse { get; init; } = string.Empty;
        public FindingSeverity Severity { get; init; } = FindingSeverity.Informational;

        /// <summary>Only storage sense is offered as an in-app toggle; everything else links to Windows.</summary>
        public bool CanApplyInApp { get; init; }
    }

    /// <summary>Retrieves the report and derives recommendations.</summary>
    public async Task<(OptimizerReport Report, IReadOnlyList<Recommendation> Recommendations)> AnalyzeAsync(CancellationToken cancellationToken = default)
    {
        var report = await _optimizer.GetReportAsync(cancellationToken).ConfigureAwait(false);
        var recommendations = new List<Recommendation>();

        if (!report.StorageSenseEnabled)
        {
            recommendations.Add(new Recommendation
            {
                Title = "Enable Storage Sense",
                Why = "Storage Sense lets Windows remove temporary files and empty the Recycle Bin automatically, which keeps free space stable without manual runs.",
                SideEffects = "Windows may delete temporary files and Recycle Bin contents older than the configured threshold.",
                HowToReverse = "Turn Storage Sense off in Settings > System > Storage, or via the toggle on this page (a registry backup is taken first).",
                CanApplyInApp = true,
                Severity = FindingSeverity.Low,
            });
        }

        if (report.Diagnostics.Any(d => d.Severity == FindingSeverity.High))
        {
            recommendations.Add(new Recommendation
            {
                Title = "Free up disk space",
                Why = "Low free space slows updates and can prevent Windows from creating restore points.",
                SideEffects = "None: this is a maintenance action, not a system change.",
                HowToReverse = "Not applicable.",
                Severity = FindingSeverity.High,
            });
        }

        recommendations.Add(new Recommendation
        {
            Title = "Review startup applications",
            Why = "Fewer sign-in programs reduce the time it takes to reach the desktop.",
            SideEffects = "Disabled programs do not start automatically; they still run when opened manually.",
            HowToReverse = "Re-enable the entry on the Startup Manager page; CleanX WIN keeps a backup of every entry it disables.",
            Severity = FindingSeverity.Informational,
        });

        recommendations.Add(new Recommendation
        {
            Title = "Keep the active power plan",
            Why = $"The active plan is '{report.PowerPlanName}'. CleanX WIN does not change power plans because that trades performance against battery life.",
            SideEffects = "None: nothing is changed.",
            HowToReverse = "Change power plans in Windows Settings > System > Power.",
            Severity = FindingSeverity.Informational,
        });

        return (report, recommendations);
    }
}
