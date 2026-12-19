namespace CleanXWIN.IntegrationTests;

using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>Platform stub with controllable known folders.</summary>
public sealed class TestPlatformInfo : IPlatformInfo
{
    public Dictionary<string, string> Folders { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int WindowsBuild { get; set; } = 22631;

    public bool IsWindows { get; set; } = true;

    public bool IsElevated { get; set; }

    public string MachineName { get; set; } = "TEST-PC";

    public string AppDataDirectory { get; set; } = Path.Combine(Path.GetTempPath(), "CleanXWIN-integration-" + Guid.NewGuid().ToString("N"));

    public string ExpandEnvironmentVariables(string value) => Environment.ExpandEnvironmentVariables(value ?? string.Empty);

    public string? GetKnownFolder(string key) => Folders.TryGetValue(key, out var value) ? value : null;
}

/// <summary>Settings service held in memory.</summary>
public sealed class TestSettingsService : ISettingsService
{
    public AppSettings Current { get; private set; } = new();

    public event EventHandler<AppSettings>? SettingsChanged;

    public Task LoadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        Current = settings;
        SettingsChanged?.Invoke(this, Current);
        return Task.CompletedTask;
    }
}
