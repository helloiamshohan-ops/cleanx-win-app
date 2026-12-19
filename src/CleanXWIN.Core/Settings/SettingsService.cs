namespace CleanXWIN.Core.Settings;

using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;

/// <summary>Loads, caches and persists application settings. Values survive restarts.</summary>
public sealed class SettingsService : ISettingsService
{
    private readonly IAppDataStore _store;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private AppSettings _current = new();

    public SettingsService(IAppDataStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    /// <inheritdoc />
    public AppSettings Current => _current;

    /// <inheritdoc />
    public event EventHandler<AppSettings>? SettingsChanged;

    /// <inheritdoc />
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var loaded = await _store.LoadSettingsAsync(cancellationToken).ConfigureAwait(false);
            _current = loaded ?? new AppSettings();
        }
        catch (Exception)
        {
            // A corrupt settings row must never stop the application from starting.
            _current = new AppSettings();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            settings.UpdatedUtc = DateTime.UtcNow;
            _current = settings;
            await _store.SaveSettingsAsync(settings, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        SettingsChanged?.Invoke(this, _current);
    }
}

/// <summary>Simple deterministic clock implementation.</summary>
public sealed class SystemClock : IClock
{
    /// <inheritdoc />
    public DateTime UtcNow => DateTime.UtcNow;

    /// <inheritdoc />
    public DateTime Now => DateTime.Now;
}
