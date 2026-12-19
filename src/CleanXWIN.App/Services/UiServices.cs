namespace CleanXWIN.App.Services;

using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CleanXWIN.Domain.Abstractions;
using CleanXWIN.Domain.Models;
using Microsoft.Win32;

/// <summary>Marshals work onto the WPF dispatcher so view models stay testable.</summary>
public interface IUiDispatcher
{
    void Post(Action action);

    bool IsOnUiThread { get; }
}

/// <inheritdoc />
public sealed class WpfUiDispatcher : IUiDispatcher
{
    /// <inheritdoc />
    public bool IsOnUiThread => Application.Current?.Dispatcher.CheckAccess() != false;

    /// <inheritdoc />
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
            return;
        }

        dispatcher.BeginInvoke(DispatcherPriority.Normal, action);
    }
}

/// <summary>A single transient notification.</summary>
public sealed class ToastMessage
{
    public required string Title { get; init; }
    public required string Message { get; init; }
    public FindingSeverity Severity { get; init; } = FindingSeverity.Informational;
}

/// <summary>In-app toast notifications. Nothing is shown when notifications are disabled.</summary>
public sealed class ToastService
{
    private readonly IUiDispatcher _dispatcher;
    private readonly ISettingsService _settings;

    public ToastService(IUiDispatcher dispatcher, ISettingsService settings)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    /// <summary>Raised whenever a toast should be displayed.</summary>
    public event EventHandler<ToastMessage>? ToastRequested;

    /// <summary>Shows a toast if the user enabled notifications.</summary>
    public void Show(string title, string message, FindingSeverity severity = FindingSeverity.Informational)
    {
        if (!_settings.Current.ShowNotifications)
        {
            return;
        }

        var toast = new ToastMessage { Title = title, Message = message, Severity = severity };
        _dispatcher.Post(() => ToastRequested?.Invoke(this, toast));
    }
}

/// <summary>Confirmation and information dialogs.</summary>
public interface IDialogService
{
    bool Confirm(string title, string message, string confirmLabel = "Continue", bool destructive = false);

    void ShowInfo(string title, string message);

    void ShowError(string title, string message);

    string? PromptForText(string title, string label, string? initialValue = null);
}

/// <inheritdoc />
public sealed class DialogService : IDialogService
{
    /// <inheritdoc />
    public bool Confirm(string title, string message, string confirmLabel = "Continue", bool destructive = false)
    {
        var dialog = new Views.ConfirmDialog(title, message, confirmLabel, destructive)
        {
            Owner = Application.Current?.MainWindow,
        };

        return dialog.ShowDialog() == true;
    }

    /// <inheritdoc />
    public void ShowInfo(string title, string message) =>
        MessageBox.Show(Application.Current?.MainWindow!, message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    /// <inheritdoc />
    public void ShowError(string title, string message) =>
        MessageBox.Show(Application.Current?.MainWindow!, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);

    /// <inheritdoc />
    public string? PromptForText(string title, string label, string? initialValue = null)
    {
        var dialog = new Views.TextPromptDialog(title, label, initialValue ?? string.Empty)
        {
            Owner = Application.Current?.MainWindow,
        };

        return dialog.ShowDialog() == true ? dialog.Value : null;
    }
}

/// <summary>Folder selection through the WPF folder dialog.</summary>
public interface IFolderPicker
{
    string? Pick(string title, string? initialDirectory = null);
}

/// <inheritdoc />
public sealed class FolderPicker : IFolderPicker
{
    /// <inheritdoc />
    public string? Pick(string title, string? initialDirectory = null)
    {
        var dialog = new OpenFolderDialog
        {
            Title = title,
            Multiselect = false,
        };

        if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
        {
            dialog.InitialDirectory = initialDirectory;
        }

        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }
}

/// <summary>Cross-page navigation requests, decoupled from the shell.</summary>
public sealed class NavigationState
{
    /// <summary>Raised when a page asks the shell to navigate.</summary>
    public event EventHandler<string>? NavigationRequested;

    /// <summary>Requests navigation to the page with the given key.</summary>
    public void Request(string pageKey)
    {
        if (!string.IsNullOrWhiteSpace(pageKey))
        {
            NavigationRequested?.Invoke(this, pageKey);
        }
    }
}

/// <summary>Shared scan state so Smart Scan and Smart Cleaner operate on the same result.</summary>
public sealed class ScanSessionState
{
    /// <summary>The most recent scan result.</summary>
    public ScanResult? LastScan { get; set; }

    /// <summary>Raised after a new result is stored.</summary>
    public event EventHandler<ScanResult>? ScanCompleted;

    /// <summary>Stores a scan result and notifies listeners.</summary>
    public void SetScanResult(ScanResult result)
    {
        LastScan = result;
        ScanCompleted?.Invoke(this, result);
    }
}
