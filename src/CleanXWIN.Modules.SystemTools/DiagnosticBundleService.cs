namespace CleanXWIN.Modules.SystemTools;

using System.Text;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using CleanXWIN.Shared;

/// <summary>
/// Builds a plain-text diagnostic bundle from real measurements, for support requests. It contains
/// no credentials, no user file paths beyond the ones already shown in the UI, and nothing leaves
/// the machine unless the user saves the file themselves.
/// </summary>
public sealed class DiagnosticBundleService
{
    private readonly ISystemInfoService _systemInfo;
    private readonly ISystemToolService _tools;
    private readonly IClock _clock;

    public DiagnosticBundleService(ISystemInfoService systemInfo, ISystemToolService tools, IClock clock)
    {
        _systemInfo = systemInfo ?? throw new ArgumentNullException(nameof(systemInfo));
        _tools = tools ?? throw new ArgumentNullException(nameof(tools));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <summary>Creates the bundle text.</summary>
    public async Task<string> BuildAsync(CancellationToken cancellationToken = default)
    {
        var snapshot = await _systemInfo.GetSnapshotAsync(cancellationToken).ConfigureAwait(false);
        var builder = new StringBuilder();

        builder.AppendLine("CleanX WIN diagnostic bundle");
        builder.AppendLine("Generated: " + _clock.UtcNow.ToString("u"));
        builder.AppendLine(new string('-', 60));
        builder.AppendLine($"Machine:        {snapshot.MachineName}");
        builder.AppendLine($"OS:             {snapshot.OperatingSystem} {snapshot.OsVersion} (build {snapshot.WindowsBuild})");
        builder.AppendLine($"Edition:        {snapshot.Edition}");
        builder.AppendLine($"Architecture:   {snapshot.Architecture}");
        builder.AppendLine($"Elevated:       {snapshot.IsElevated}");
        builder.AppendLine($"CPU:            {snapshot.CpuName} ({snapshot.CpuCores} cores / {snapshot.CpuLogicalProcessors} threads)");
        builder.AppendLine($"Memory:         {Humanize.Bytes((long)snapshot.TotalPhysicalMemoryBytes)} ({snapshot.MemoryLoadPercent:0.#}% in use)");

        foreach (var disk in snapshot.Disks)
        {
            builder.AppendLine(disk.IsReady
                ? $"Disk {disk.Name,-4}    {Humanize.Bytes(disk.FreeBytes)} free of {Humanize.Bytes(disk.TotalBytes)} ({disk.FileSystem})"
                : $"Disk {disk.Name,-4}    not ready");
        }

        builder.AppendLine(new string('-', 60));
        builder.AppendLine("Registered diagnostic tools:");
        foreach (var tool in _tools.GetTools())
        {
            builder.AppendLine($"  - {tool.Title}: {tool.CommandLine}{(tool.RequiresElevation ? " (requires elevation)" : string.Empty)}");
        }

        builder.AppendLine(new string('-', 60));
        builder.AppendLine("This bundle is generated locally and is not uploaded anywhere.");

        return builder.ToString();
    }
}
